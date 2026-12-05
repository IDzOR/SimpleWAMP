using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    public static class Configuration
    {
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Regex Placeholders = new Regex(@"\{(?:path|port|rootdir|mysqlport)\}", RegexOptions.CultureInvariant);

        public static string Render(string template, string folder, LauncherSettings settings, int port)
        {
            // Templates append their own separator; even C:/ is a prefix (C:) here.
            var path = folder.Replace('\\', '/').TrimEnd('/');
            var root = ResolveRoot(folder, settings.RootDirectory);
            return Placeholders.Replace(template, match =>
            {
                switch (match.Value)
                {
                    case "{path}": return path;
                    case "{port}": return port.ToString(CultureInfo.InvariantCulture);
                    case "{rootdir}": return root;
                    default: return settings.MariaDbPort.ToString(CultureInfo.InvariantCulture);
                }
            });
        }

        public static string ResolveRoot(string folder, string rootDirectory)
        {
            var path = folder.Replace('\\', '/');
            var root = rootDirectory.Replace('\\', '/').Replace("{path}", path.TrimEnd('/'));
            if (rootDirectory == "{path}") return path;
            if (root.StartsWith("/", System.StringComparison.Ordinal) || Regex.IsMatch(root, @"^[A-Za-z]:/")) return root;
            return path.TrimEnd('/') + "/" + root;
        }

        public static void Generate(string folder, LauncherSettings settings)
        {
            folder = Path.GetFullPath(folder);
            Write("httpd.conf", "apache2/conf/httpd.conf", settings.ApachePort);
            Write("my.ini", "mysql/my.ini", settings.MariaDbPort);
            Write("php.ini", "php/php.ini", settings.ApachePort);

            void Write(string template, string destination, int port)
            {
                var text = File.ReadAllText(Path.Combine(folder, "settings", template), Utf8);
                var output = Path.Combine(folder, destination);
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllText(output, Render(text, folder, settings, port), Utf8);
            }
        }
    }
}
