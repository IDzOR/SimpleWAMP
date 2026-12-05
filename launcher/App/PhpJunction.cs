using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    // Lease an ASCII mount point without following any pre-existing alias while inspecting or deleting it.
    internal sealed class PhpJunction : IDisposable
    {
        private const uint MountPointTag = 0xa0000003;
        private const uint SetReparsePoint = 0x000900a4, GetReparsePoint = 0x000900a8;
        private const int MaxReparseBytes = 16 * 1024;
        private readonly SafeFileHandle rootHandle, aliasHandle;
        private readonly LauncherLog log;
        private readonly bool created;
        internal string Path { get; }

        private PhpJunction(string path, SafeFileHandle rootHandle, SafeFileHandle aliasHandle, bool created, LauncherLog log)
        {
            Path = path;
            this.rootHandle = rootHandle;
            this.aliasHandle = aliasHandle;
            this.created = created;
            this.log = log;
        }

        internal static PhpJunction TryOpen(string target, LauncherLog log)
        {
            if (target.Length < 3 || target[1] != ':' || target[2] != '\\')
            {
                log.Write("PHP: junction requires a local drive-letter target");
                return null;
            }
            var substitute = @"\??\" + target;
            var buffer = MakeMountPointBuffer(substitute, target);
            if (buffer == null)
            {
                log.Write("PHP: junction target exceeds the reparse buffer limit");
                return null;
            }
            using (var identity = WindowsIdentity.GetCurrent())
            using (var process = Process.GetCurrentProcess())
            using (var sha = SHA256.Create())
            {
                var user = identity.User;
                string key = BitConverter.ToString(sha.ComputeHash(Encoding.Unicode.GetBytes(target))).Replace("-", "").ToLowerInvariant();
                string name = "SimpleWAMP-links-" + user.Value + "-" + process.SessionId.ToString(CultureInfo.InvariantCulture);
                foreach (var location in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.CommonApplicationData })
                {
                    try
                    {
                        string parent = Environment.GetFolderPath(location);
                        if (parent.Length == 0 || Configuration.NeedsPhpShortPath(parent))
                        {
                            log.Write("PHP: no ASCII junction directory under " + location);
                            continue;
                        }
                        var result = OpenAt(System.IO.Path.Combine(parent, name), key, substitute, buffer, user, log);
                        log.Write($"PHP: using ASCII junction ({(result.created ? "created" : "reused")}): {result.Path}");
                        return result;
                    }
                    catch (Exception e) when (IsPathFailure(e))
                    {
                        log.Write($"PHP: junction unavailable under {location}: {e.Message}");
                    }
                }
            }
            return null;
        }

        internal static bool IsPathFailure(Exception e) => Configuration.IsIoError(e) || e is Win32Exception ||
            e is SecurityException || e is ArgumentException || e is NotSupportedException;

        private static PhpJunction OpenAt(string root, string key, string substitute, byte[] buffer, SecurityIdentifier user, LauncherLog log)
        {
            // CommonApplicationData can be shared. Secure a new root atomically and reject untrusted existing roots.
            var security = new DirectorySecurity();
            security.SetOwner(user);
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(root, security);
            var rootHandle = OpenDirectory(root, 0);
            bool keep = false, created = false;
            SafeFileHandle alias = null;
            string path = System.IO.Path.Combine(root, key);
            try
            {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Junction cache directory is a reparse point: " + root);
                CheckPrivateDirectory(root, user);

                created = CreateDirectory(path, IntPtr.Zero);
                if (!created && Marshal.GetLastWin32Error() != 183) // ERROR_ALREADY_EXISTS
                    throw Error("Create junction directory", path);
                alias = OpenDirectory(path, created ? 0x40010000u : 0u); // GENERIC_WRITE | DELETE for our own entry only
                if (created && !DeviceIoControl(alias, SetReparsePoint, buffer, buffer.Length, null, 0, out _, IntPtr.Zero))
                    throw Error("Set junction target", path);
                if (!MatchesTarget(alias, substitute))
                    throw new IOException("Existing entry is not a junction to this package: " + path);
                if (!File.Exists(System.IO.Path.Combine(path, "php", "ext", "php_mysqli.dll")) ||
                    !Directory.Exists(System.IO.Path.Combine(path, "apache2", "logs")) ||
                    !Directory.Exists(System.IO.Path.Combine(path, "tmp")))
                    throw new IOException("Junction did not resolve to the PHP package files: " + path);
                keep = true;
                return new PhpJunction(path, rootHandle, alias, created, log);
            }
            finally
            {
                if (!keep)
                {
                    if (created && alias != null) RemoveOwnedEntry(alias, path, log);
                    alias?.Dispose();
                    rootHandle.Dispose();
                }
            }
        }

        private static void CheckPrivateDirectory(string root, SecurityIdentifier user)
        {
            var security = Directory.GetAccessControl(root, AccessControlSections.Owner | AccessControlSections.Access);
            var owner = security.GetOwner(typeof(SecurityIdentifier));
            if (!user.Equals(owner) || !security.AreAccessRulesProtected)
                throw new IOException("Junction cache directory is not private: " + root);
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (rule.AccessControlType == AccessControlType.Allow && !user.Equals(rule.IdentityReference))
                    throw new IOException("Junction cache directory is accessible to another principal: " + root);
        }

        private static byte[] MakeMountPointBuffer(string substitute, string printName)
        {
            // REPARSE_DATA_BUFFER: 8-byte header, 8-byte mount-point offsets/lengths, then two UTF-16LE names.
            byte[] sub = Encoding.Unicode.GetBytes(substitute), print = Encoding.Unicode.GetBytes(printName);
            if (sub.Length + print.Length + 20 > MaxReparseBytes) return null;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(MountPointTag);
                writer.Write((ushort)(sub.Length + print.Length + 12));
                writer.Write((ushort)0);
                writer.Write((ushort)0);
                writer.Write((ushort)sub.Length);
                writer.Write((ushort)(sub.Length + 2));
                writer.Write((ushort)print.Length);
                writer.Write(sub);
                writer.Write((ushort)0);
                writer.Write(print);
                writer.Write((ushort)0);
                return stream.ToArray();
            }
        }

        private static bool MatchesTarget(SafeFileHandle alias, string substitute)
        {
            var data = new byte[MaxReparseBytes];
            if (!DeviceIoControl(alias, GetReparsePoint, null, 0, data, data.Length, out int used, IntPtr.Zero) ||
                used < 16 || BitConverter.ToUInt32(data, 0) != MountPointTag) return false;
            int start = 16 + BitConverter.ToUInt16(data, 8), length = BitConverter.ToUInt16(data, 10);
            return length % 2 == 0 && start + length <= used &&
                string.Equals(Encoding.Unicode.GetString(data, start, length), substitute, StringComparison.Ordinal);
        }

        public void Dispose()
        {
            try { if (created && !aliasHandle.IsClosed) RemoveOwnedEntry(aliasHandle, Path, log); }
            finally { aliasHandle.Dispose(); rootHandle.Dispose(); }
        }

        private static void RemoveOwnedEntry(SafeFileHandle handle, string path, LauncherLog log)
        {
            // FileDispositionInfo on the original OPEN_REPARSE_POINT handle removes only this entry,
            // even if the package is nonempty. Never recurse, resolve the alias, or delete by name.
            byte delete = 1; // FILE_DISPOSITION_INFO.DeleteFile is a BOOLEAN (one byte).
            if (SetFileInformationByHandle(handle, 4, ref delete, 1))
                log.Write("PHP: removed owned junction entry: " + path);
            else log.Write("Warning: " + Error("Remove junction entry", path).Message);
        }

        private static SafeFileHandle OpenDirectory(string path, uint access)
        {
            // OPEN_EXISTING | FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT;
            // deny FILE_SHARE_DELETE so the leased directory entry cannot be switched by name.
            var handle = CreateFile(path, access, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (!handle.IsInvalid) return handle;
            var error = Error("Open junction directory", path);
            handle.Dispose();
            throw error;
        }

        private static Win32Exception Error(string action, string path)
        {
            int code = Marshal.GetLastWin32Error();
            return new Win32Exception(code, $"{action} '{path}': {new Win32Exception(code).Message} (Win32 {code})");
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool CreateDirectory(string path, IntPtr security);
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint control, byte[] input, int inputSize,
            [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, ref byte info, uint size);
    }
}
