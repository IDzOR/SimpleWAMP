using System;
using System.Collections.Generic;
using System.IO;

namespace SimpleWamp.Core
{
    public static class LogFiles
    {
        public const string ApacheError = "apache2/logs/error.log";
        public const string ApacheAccess = "apache2/logs/access.log";
        public const string PhpError = "apache2/logs/php_error.log";
        public const string MariaDbError = "mysql/data/mysql_error.log";
        public const string Launcher = "logs/simplewamp.log";
        public const string ApacheConsole = "logs/apache-console.log";
        public const string MariaDbConsole = "logs/mariadb-console.log";
        private const long RotationLimit = 10L * 1024 * 1024;

        public static string ServerConsole(ServerKind server) => server == ServerKind.Apache ? ApacheConsole : MariaDbConsole;

        public static IEnumerable<string> RotateServerLogs(string folder, ServerKind server)
        {
            var names = server == ServerKind.Apache
                ? new[] { ApacheError, ApacheAccess, PhpError, ServerConsole(server) }
                : new[] { MariaDbError, ServerConsole(server) };
            foreach (var name in names)
                if (Rotate(Path.Combine(folder, name))) yield return name;
        }

        public static bool Rotate(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length <= RotationLimit) return false;
            var previous = path + ".1";
            if (File.Exists(previous)) File.Replace(path, previous, null);
            else File.Move(path, previous);
            return true;
        }

        public static long Length(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? file.Length : 0;
        }

        public static bool ContainsSince(string path, long offset, string text)
        {
            if (!File.Exists(path)) return false;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (stream.Length < offset) return false;
                stream.Position = offset;
                using (var reader = new StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                        if (line.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    return false;
                }
            }
        }
    }
}
