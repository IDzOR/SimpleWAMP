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
    // Self-repairs empty plain directory stubs or stray junctions inside the verified-private root,
    // adopts verified stale junctions so they are cleaned up on normal exit, and never touches foreign files or targets.
    internal sealed class PhpJunction : IDisposable
    {
        private const uint MountPointTag = 0xa0000003;
        private const uint SetReparsePoint = 0x000900a4, GetReparsePoint = 0x000900a8;
        private const uint DeleteAccess = 0x00010000u;
        private const uint WriteDeleteAccess = 0x40010000u;
        private const int MaxReparseBytes = 16 * 1024;
        private readonly SafeFileHandle rootHandle, aliasHandle;
        private readonly string rootPath;
        private readonly LauncherLog log;
        private readonly bool owned;
        private readonly string mode;
        internal string Path { get; }

        private PhpJunction(string rootPath, string path, SafeFileHandle rootHandle, SafeFileHandle aliasHandle, bool owned, string mode, LauncherLog log)
        {
            this.rootPath = rootPath;
            Path = path;
            this.rootHandle = rootHandle;
            this.aliasHandle = aliasHandle;
            this.owned = owned;
            this.mode = mode;
            this.log = log;
        }

        internal static PhpJunction TryOpen(string target, LauncherLog log)
        {
            try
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
                    if (user == null)
                    {
                        log.Write("PHP: current user SID is unavailable");
                        return null;
                    }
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
                            log.Write($"PHP: using ASCII junction ({result.mode}): {result.Path}");
                            return result;
                        }
                        catch (Exception e)
                        {
                            log.Write($"PHP: junction unavailable under {location}: {e.Message}");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                // Catch-all so no unexpected system error ever breaks startup.
                log.Write("PHP: junction unavailable: " + e.Message);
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
            bool keep = false, created = false, owned = false;
            string mode = "created";
            SafeFileHandle alias = null;
            string path = System.IO.Path.Combine(root, key);
            try
            {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Junction cache directory is a reparse point: " + root);
                CheckPrivateDirectory(root, user);

                created = CreateDirectory(path, IntPtr.Zero);
                if (!created)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != 183) throw Error("Create junction directory", path); // ERROR_ALREADY_EXISTS
                    created = TryRepairExistingEntry(path, substitute, log, out alias, out owned, out mode);
                }

                if (created)
                {
                    alias = OpenDirectory(path, WriteDeleteAccess);
                    if (!DeviceIoControl(alias, SetReparsePoint, buffer, buffer.Length, null, 0, out _, IntPtr.Zero))
                        throw Error("Set junction target", path);
                    owned = true;
                    mode = "created";
                }

                if (!MatchesTarget(alias, substitute))
                    throw new IOException("Existing entry is not a junction to this package: " + path);
                // The target is the package or a single PHP folder; both must show the same folders through the alias.
                var folders = Directory.GetDirectories(substitute.Substring(@"\??\".Length));
                if (folders.Length == 0 || !Array.TrueForAll(folders, item => Directory.Exists(System.IO.Path.Combine(path, System.IO.Path.GetFileName(item)))))
                    throw new IOException("Junction did not resolve to its target folder: " + path);
                keep = true;
                return new PhpJunction(root, path, rootHandle, alias, owned, mode, log);
            }
            finally
            {
                if (!keep)
                {
                    if (created)
                    {
                        if (alias != null) RemoveOwnedEntry(alias, path, log);
                        else RemoveDirectory(path); // Clean up empty stub if OpenDirectory failed before acquiring handle.
                    }
                    alias?.Dispose();
                    rootHandle.Dispose();
                }
            }
        }

        private static bool TryRepairExistingEntry(string path, string substitute, LauncherLog log,
            out SafeFileHandle adoptedHandle, out bool owned, out string mode)
        {
            adoptedHandle = null;
            owned = false;
            mode = "reused";
            FileAttributes attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.Directory) == 0)
            {
                // Foreign regular file: never modify or delete it.
                throw new IOException("Existing entry is not a junction to this package: " + path);
            }
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                var existing = OpenDirectory(path, DeleteAccess);
                if (MatchesTarget(existing, substitute))
                {
                    // Verified stale junction to this package; adopt and remove the reparse point on exit.
                    adoptedHandle = existing;
                    owned = true;
                    mode = "adopted";
                    return false;
                }
                // Stray junction pointing elsewhere inside our private root; remove ONLY the reparse point and recreate.
                try { RemoveOwnedEntry(existing, path, log); }
                finally { existing.Dispose(); }
                if (!CreateDirectory(path, IntPtr.Zero)) throw Error("Recreate junction directory", path);
                log.Write("PHP: repaired stray junction entry: " + path);
                return true;
            }
            // Plain directory stub left by an interrupted start; RemoveDirectory only succeeds if it is completely empty.
            if (RemoveDirectory(path))
            {
                log.Write("PHP: removed stale empty directory before creating junction: " + path);
                if (!CreateDirectory(path, IntPtr.Zero)) throw Error("Recreate junction directory", path);
                return true;
            }
            throw new IOException("Existing entry is not a junction to this package: " + path);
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
            try { if (owned && !aliasHandle.IsClosed) RemoveOwnedEntry(aliasHandle, Path, log); }
            finally
            {
                aliasHandle.Dispose();
                rootHandle.Dispose();
                // Best-effort cleanup of an empty per-session root (non-recursive; fails harmlessly if other copies use it).
                RemoveDirectory(rootPath);
            }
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
            // OPEN_EXISTING | FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT.
            // Protection against tampering relies on the private, protected DACL and owner check on the per-SID/session
            // root (NTFS does not enforce share modes on handles opened with desired access 0).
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
        [DllImport("kernel32.dll", EntryPoint = "RemoveDirectoryW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool RemoveDirectory(string path);
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint control, byte[] input, int inputSize,
            [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, ref byte info, uint size);
    }
}
