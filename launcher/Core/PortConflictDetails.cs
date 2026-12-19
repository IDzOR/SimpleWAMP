using System;

namespace SimpleWamp.Core
{
    public readonly struct PortConflictDetails
    {
        public PortConflictDetails(int port, int? pid, string executable)
        {
            Port = port;
            Pid = pid;
            Executable = executable?.ToLowerInvariant();
        }

        public int Port { get; }
        public int? Pid { get; }
        public string Executable { get; }

        public static PortConflictDetails Resolve(int port, int? pid, Func<int, string> resolveExecutable) =>
            new PortConflictDetails(port, pid, pid.HasValue ? resolveExecutable(pid.Value) : null);

        public string ShortText(Localizer text) => text.PortConflictShort(Port, Executable, Pid);
        public string FullText(Localizer text) => text.PortConflict(Port, Executable, Pid);
    }
}
