using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace SimpleWamp.App
{
    internal sealed class ProcessJob : IDisposable
    {
        private readonly Native.Handle job;

        internal ProcessJob()
        {
            // No name or inheritable handle: only this launcher can accidentally keep the job alive.
            job = Native.CreateJobObject(IntPtr.Zero, null);
            if (job.IsInvalid) throw Native.Error("CreateJobObject");
            var limits = new Native.ExtendedLimitInformation
            {
                BasicLimitInformation = new Native.BasicLimitInformation { LimitFlags = Native.KillOnJobClose }
            };
            if (!Native.SetInformationJobObject(job, Native.JobExtendedLimitInformation, ref limits,
                (uint)Marshal.SizeOf<Native.ExtendedLimitInformation>()))
            {
                var error = Native.Error("SetInformationJobObject");
                job.Dispose();
                throw error;
            }
        }

        internal bool IsEmpty
        {
            get
            {
                if (!Native.QueryInformationJobObject(job, Native.JobBasicAccountingInformation, out var info,
                    (uint)Marshal.SizeOf<Native.BasicAccountingInformation>(), IntPtr.Zero))
                    throw Native.Error("QueryInformationJobObject (accounting)");
                return info.ActiveProcesses == 0;
            }
        }

        internal HashSet<int> ProcessIds()
        {
            for (int capacity = 8; capacity <= 4096; capacity *= 2)
            {
                var bytes = 2 * sizeof(uint) + capacity * IntPtr.Size;
                var buffer = Marshal.AllocHGlobal(bytes);
                try
                {
                    if (!Native.QueryJobProcessIds(job, Native.JobBasicProcessIdList, buffer, (uint)bytes, IntPtr.Zero))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == 234) continue; // ERROR_MORE_DATA
                        throw Native.Error("QueryInformationJobObject (PIDs)", error);
                    }
                    int count = Marshal.ReadInt32(buffer, sizeof(uint));
                    var pids = new HashSet<int>();
                    for (int i = 0; i < count; i++)
                        pids.Add(checked((int)Marshal.ReadIntPtr(buffer, 2 * sizeof(uint) + i * IntPtr.Size).ToInt64()));
                    return pids;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            throw new InvalidOperationException("Too many processes in the server job.");
        }

        internal bool Owns(int pid)
        {
            if (pid <= 0) return false;
            using (var handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, pid))
                return !handle.IsInvalid && Native.IsProcessInJob(handle, job, out bool member) && member;
        }

        internal ChildProcess StartWithEnvironment(string executable, string workingDirectory,
            IReadOnlyDictionary<string, string> overrides, string[] arguments) =>
            StartChild(executable, workingDirectory, null, overrides, arguments);

        internal ChildProcess StartWithConsoleLog(string executable, string workingDirectory, string consoleLog, params string[] arguments) =>
            StartChild(executable, workingDirectory, consoleLog, null, arguments);

        private ChildProcess StartChild(string executable, string workingDirectory, string consoleLog,
            IReadOnlyDictionary<string, string> overrides, string[] arguments)
        {
            var command = new StringBuilder(string.Join(" ", new[] { executable }.Concat(arguments).Select(Quote)));
            using (var input = OpenChildHandle("NUL", 0xC0000000, 3)) // GENERIC_READ | GENERIC_WRITE, OPEN_EXISTING
            using (var output = consoleLog == null ? null : OpenChildHandle(consoleLog, 0x0004, 4)) // FILE_APPEND_DATA, OPEN_ALWAYS
                return StartWithHandles(executable, workingDirectory, command, input, output ?? input, overrides);
        }

        private ChildProcess StartWithHandles(string executable, string workingDirectory, StringBuilder command,
            Native.Handle input, Native.Handle output, IReadOnlyDictionary<string, string> overrides)
        {
            IntPtr bytes = IntPtr.Zero, list = IntPtr.Zero, jobs = IntPtr.Zero, handles = IntPtr.Zero, environment = IntPtr.Zero;
            bool initialized = false;
            try
            {
                Native.InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref bytes);
                if (bytes == IntPtr.Zero) throw Native.Error("InitializeProcThreadAttributeList (size)");
                list = Marshal.AllocHGlobal(bytes);
                if (!Native.InitializeProcThreadAttributeList(list, 2, 0, ref bytes))
                    throw Native.Error("InitializeProcThreadAttributeList");
                initialized = true;
                jobs = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(jobs, job.DangerousGetHandle());
                if (!Native.UpdateProcThreadAttribute(list, 0, (IntPtr)Native.ProcThreadAttributeJobList, jobs,
                    (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                    throw Native.Error("UpdateProcThreadAttribute (job list)");

                // Inherit exactly NUL and, for servers, one shared append handle for stdout/stderr.
                var stdin = input.DangerousGetHandle();
                var stdout = output.DangerousGetHandle();
                int handleCount = stdin == stdout ? 1 : 2;
                handles = Marshal.AllocHGlobal(handleCount * IntPtr.Size);
                Marshal.WriteIntPtr(handles, stdin);
                if (handleCount == 2) Marshal.WriteIntPtr(handles, IntPtr.Size, stdout);
                if (!Native.UpdateProcThreadAttribute(list, 0, (IntPtr)Native.ProcThreadAttributeHandleList, handles,
                    (IntPtr)(handleCount * IntPtr.Size), IntPtr.Zero, IntPtr.Zero))
                    throw Native.Error("UpdateProcThreadAttribute (handle list)");

                // Assign at creation, not after: killing the launcher at any point cannot orphan a child.
                var startup = new Native.StartupInfoEx
                {
                    StartupInfo = new Native.StartupInfo
                    {
                        Size = (uint)Marshal.SizeOf<Native.StartupInfoEx>(), Flags = Native.StartfUseStdHandles,
                        StandardInput = stdin, StandardOutput = stdout, StandardError = stdout
                    },
                    AttributeList = list
                };
                const uint CreateUnicodeEnvironment = 0x00000400;
                uint flags = Native.CreateNoWindow | Native.ExtendedStartupInfoPresent;
                if (overrides != null)
                {
                    var block = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
                        block[(string)item.Key] = (string)item.Value;
                    foreach (var item in overrides) block[item.Key] = item.Value;
                    // Environment is copied by CreateProcess; the parent and other children are untouched.
                    environment = Marshal.StringToHGlobalUni(string.Join("\0", block.Select(item => item.Key + "=" + item.Value)) + "\0");
                    flags |= CreateUnicodeEnvironment;
                }
                if (!Native.CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, true,
                    flags, environment, workingDirectory, ref startup, out var info))
                    throw Native.Error("CreateProcess: " + System.IO.Path.GetFileName(executable));
                using (var thread = new Native.Handle(info.Thread))
                    return new ChildProcess(info.ProcessId, new Native.Handle(info.Process));
            }
            finally
            {
                if (initialized) Native.DeleteProcThreadAttributeList(list);
                Marshal.FreeHGlobal(environment);
                Marshal.FreeHGlobal(handles);
                Marshal.FreeHGlobal(jobs);
                Marshal.FreeHGlobal(list);
                GC.KeepAlive(job);
            }
        }

        private static Native.Handle OpenChildHandle(string path, uint access, uint disposition)
        {
            var security = new Native.SecurityAttributes
            {
                Length = (uint)Marshal.SizeOf<Native.SecurityAttributes>(), InheritHandle = 1
            };
            // Permit log readers and Apache's worker to share the file while the server is running.
            var handle = Native.CreateFile(path, access, 3, ref security, disposition, 0, IntPtr.Zero);
            if (handle.IsInvalid) throw Native.Error("Open child standard handle: " + path);
            return handle;
        }

        // The Windows CRT treats backslashes immediately before a quote specially.
        private static string Quote(string arg)
        {
            var quoted = new StringBuilder("\"");
            int slashes = 0;
            foreach (char ch in arg)
            {
                if (ch == '\\') { slashes++; continue; }
                quoted.Append('\\', ch == '"' ? 2 * slashes + 1 : slashes).Append(ch);
                slashes = 0;
            }
            return quoted.Append('\\', 2 * slashes).Append('"').ToString();
        }

        internal void Terminate()
        {
            if (Native.TerminateJobObject(job, 1)) return;
            var error = Native.Error("TerminateJobObject");
            if (!IsEmpty) throw error;
        }

        public void Dispose() => job.Dispose();
    }

    internal sealed class ChildProcess : IDisposable
    {
        private readonly Native.Handle handle;
        internal int Id { get; }

        internal ChildProcess(int id, Native.Handle handle)
        {
            Id = id;
            this.handle = handle;
        }

        internal bool HasExited => Wait(0);

        internal bool Wait(uint milliseconds)
        {
            switch (Native.WaitForSingleObject(handle, milliseconds))
            {
                case Native.WaitObject0: return true;
                case Native.WaitTimeout: return false;
                default: throw Native.Error("WaitForSingleObject (process)");
            }
        }

        internal uint ExitCode => Native.GetExitCodeProcess(handle, out uint code) ? code : throw Native.Error("GetExitCodeProcess");

        public void Dispose() => handle.Dispose();
    }
}
