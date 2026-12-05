using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class SingleInstance : IDisposable
    {
        private readonly Mutex mutex;
        internal EventWaitHandle Activate { get; }
        internal bool IsPrimary { get; }

        internal SingleInstance(string folder)
        {
            var names = InstanceNames.ForFolder(FinalDirectoryName(folder));
            // Make the auto-reset event available before publishing mutex ownership.
            Activate = new EventWaitHandle(false, EventResetMode.AutoReset, names.Activate);
            try
            {
                mutex = new Mutex(true, names.Mutex, out bool created);
                IsPrimary = created;
            }
            catch
            {
                Activate.Dispose();
                throw;
            }
        }

        private static string FinalDirectoryName(string folder)
        {
            string path = folder.TrimEnd('\\', '/');
            if (path.Length == 2 && path[1] == ':') path = folder; // Keep the slash of a drive root.
            using (var handle = CreateFile(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero)) // OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS
            {
                if (handle.IsInvalid) return folder;
                var canonical = new StringBuilder(32768);
                uint size = GetFinalPathNameByHandle(handle, canonical, (uint)canonical.Capacity, 0);
                if (size == 0 || size >= canonical.Capacity) return folder;
                var resolved = canonical.ToString();
                if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + resolved.Substring(8);
                return resolved.StartsWith(@"\\?\", StringComparison.Ordinal) ? resolved.Substring(4) : resolved;
            }
        }

        public void Dispose()
        {
            if (IsPrimary) mutex.ReleaseMutex();
            mutex.Dispose();
            Activate.Dispose();
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern Native.Handle CreateFile(string path, uint access, uint share, IntPtr attributes, uint disposition,
            uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(Native.Handle file, StringBuilder path, uint capacity, uint flags);
    }
}
