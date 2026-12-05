using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleWamp.Core
{
    public enum ServerKind { Apache, MariaDb }
    public enum ServerPhase { None, Starting, Stopping, Restarting }
    public enum ServerStatus { Stopped, Starting, Running, Stopping, Restarting, Unresponsive }

    public static class ServerState
    {
        public static ServerStatus Observe(ServerPhase phase, bool alive, bool acceptsConnections)
        {
            switch (phase)
            {
                case ServerPhase.Starting: return ServerStatus.Starting;
                case ServerPhase.Stopping: return ServerStatus.Stopping;
                case ServerPhase.Restarting: return ServerStatus.Restarting;
                default: return !alive ? ServerStatus.Stopped : acceptsConnections ? ServerStatus.Running : ServerStatus.Unresponsive;
            }
        }
    }

    public static class ServerEvents
    {
        public static string Shutdown(ServerKind kind, int pid) => kind == ServerKind.MariaDb
            ? "MySQLShutdown" + Decimal(pid) : "ap" + Decimal(pid) + "_shutdown";

        public static string ApacheRestart(int parentPid) => "ap" + Decimal(parentPid) + "_restart";

        private static string Decimal(int pid) => pid.ToString(CultureInfo.InvariantCulture);
    }

    public sealed class InstanceNames
    {
        public string Mutex { get; }
        public string Activate => Mutex + ".Activate";

        private InstanceNames(string mutex) => Mutex = mutex;

        // The application supplies an absolute Windows directory path.
        public static InstanceNames ForFolder(string absoluteFolder)
        {
            var path = absoluteFolder.Replace('\\', '/').TrimEnd('/').ToUpperInvariant();
            using (var sha256 = SHA256.Create())
            {
                var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(path));
                return new InstanceNames(@"Local\SimpleWAMP." + BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant());
            }
        }
    }
}
