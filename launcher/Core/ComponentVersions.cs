using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    // D-R3-13: Reads component versions from the actual installed files first; BUILD-INFO.txt is fallback only.
    public static class ComponentVersions
    {
        private static readonly Regex VersionToken = new Regex(@"\A\d+\.\d+(?:\.\d+)?[0-9A-Za-z._+-]*\z", RegexOptions.CultureInvariant);
        private static readonly Regex PhpVersionConst = new Regex(@"VERSION\s*=\s*['""]([^'""]+)['""]", RegexOptions.CultureInvariant);
        private static readonly Regex JsonVersion = new Regex(@"""version""\s*:\s*""([^""]+)""", RegexOptions.CultureInvariant);

        public static IReadOnlyList<KeyValuePair<string, string>> Read(string folder, Func<string, string> readBinaryVersion)
        {
            var fallback = ReadBuildInfo(folder, out string fallbackVc);
            string Binary(string relative)
            {
                if (readBinaryVersion == null) return null;
                var path = Path.Combine(folder, relative);
                if (!File.Exists(path)) return null;
                try { return Normalize(readBinaryVersion(path)); }
                catch { return null; }
            }

            string Fallback(string key) => fallback.TryGetValue(key, out string v) ? v : null;

            var apache = Binary(Path.Combine("apache2", "bin", "httpd.exe")) ?? Fallback("apache");
            var php = Binary(Path.Combine("php", "php.exe")) ?? Fallback("php");
            var mariadb = Binary(Path.Combine("mysql", "bin", "mariadbd.exe")) ?? Fallback("mariadb");
            var pma = ReadPhpMyAdminVersion(folder) ?? Fallback("pma");
            var vc = Binary(Path.Combine("apache2", "bin", "vcruntime140.dll"))
                ?? Binary(Path.Combine("php", "vcruntime140.dll"))
                ?? fallbackVc;

            return new[]
            {
                new KeyValuePair<string, string>("Apache", apache),
                new KeyValuePair<string, string>("PHP", php),
                new KeyValuePair<string, string>("MariaDB", mariadb),
                new KeyValuePair<string, string>("phpMyAdmin", pma),
                new KeyValuePair<string, string>("VC++ runtime", vc)
            };
        }

        public static string ReadPhpMyAdminVersion(string folder)
        {
            var pmaDir = Path.Combine(folder, "phpmyadmin");
            if (!Directory.Exists(pmaDir)) return null;

            // 1. RELEASE-DATE-<version> file shipped in phpMyAdmin releases.
            const string prefix = "RELEASE-DATE-";
            try
            {
                var release = Directory.EnumerateFiles(pmaDir, prefix + "*")
                    .Select(Path.GetFileName)
                    .Where(name => name != null && name.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(name => name.Substring(prefix.Length).Trim())
                    .FirstOrDefault(v => VersionToken.IsMatch(v));
                if (release != null) return release;
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { }

            // 2. libraries/classes/Version.php (or src/Version.php) VERSION constant.
            foreach (var rel in new[] { Path.Combine("libraries", "classes", "Version.php"), Path.Combine("src", "Version.php") })
            {
                var versionFile = Path.Combine(pmaDir, rel);
                if (!File.Exists(versionFile)) continue;
                try
                {
                    var match = PhpVersionConst.Match(File.ReadAllText(versionFile));
                    if (match.Success)
                    {
                        var normalized = Normalize(match.Groups[1].Value);
                        if (normalized != null) return normalized;
                    }
                }
                catch (Exception e) when (Configuration.IsIoError(e)) { }
            }

            // 3. package.json "version" field.
            var pkgJson = Path.Combine(pmaDir, "package.json");
            if (File.Exists(pkgJson))
            {
                try
                {
                    var match = JsonVersion.Match(File.ReadAllText(pkgJson));
                    if (match.Success)
                    {
                        var normalized = Normalize(match.Groups[1].Value);
                        if (normalized != null) return normalized;
                    }
                }
                catch (Exception e) when (Configuration.IsIoError(e)) { }
            }

            return null;
        }

        private static Dictionary<string, string> ReadBuildInfo(string folder, out string vc)
        {
            var versions = new Dictionary<string, string>(StringComparer.Ordinal);
            vc = null;
            var path = Path.Combine(folder, "BUILD-INFO.txt");
            if (!File.Exists(path)) return versions;
            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    var match = Regex.Match(line, @"^(apache|php|mariadb|pma)\s+(\S+)");
                    if (match.Success) versions[match.Groups[1].Value] = match.Groups[2].Value;
                    const string label = "VC++ runtime (app-local): ";
                    if (line.StartsWith(label, StringComparison.Ordinal)) vc = Normalize(line.Substring(label.Length));
                }
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { }
            return versions;
        }

        internal static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var cleaned = raw.Trim().Replace(", ", ".").Replace(',', '.');
            return cleaned.Length == 0 ? null : cleaned;
        }
    }
}
