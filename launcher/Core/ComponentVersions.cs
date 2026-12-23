using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    // Reads component versions from the actual installed files first; BUILD-INFO.txt is fallback only.
    public static class ComponentVersions
    {
        private static readonly Regex StrictReleaseVersion = new Regex(@"\A(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.]+))?\z", RegexOptions.CultureInvariant);
        private static readonly Regex FourPartTrailingZero = new Regex(@"\A(\d+\.\d+\.\d+)\.0\z", RegexOptions.CultureInvariant);
        private static readonly Regex PhpVersionConst = new Regex(@"VERSION\s*=\s*['""]([^'""]+)['""]", RegexOptions.CultureInvariant);
        private static readonly Regex JsonVersion = new Regex(@"""version""\s*:\s*""([^""]+)""", RegexOptions.CultureInvariant);

        public static IReadOnlyList<KeyValuePair<string, string>> Read(string folder, Func<string, string> readBinaryVersion, PhpInstallation selectedPhp = null)
        {
            var layout = new PackageLayout(folder);
            var fallback = ReadBuildInfo(layout, out string fallbackVc);
            string Binary(string relative, bool trimFourthZero)
            {
                if (readBinaryVersion == null) return null;
                var path = layout.At(relative);
                if (!File.Exists(path)) return null;
                try { return NormalizeVersion(readBinaryVersion(path), trimFourthZero); }
                catch { return null; }
            }

            string Fallback(string key, bool trimFourthZero) =>
                fallback.TryGetValue(key, out string v) ? NormalizeVersion(v, trimFourthZero) : null;

            var apache = Binary(PackageLayout.Relative.ApacheExe, true) ?? Fallback("apache", true);
            var php = selectedPhp?.Version ?? Binary(PackageLayout.Relative.PhpExe, true) ?? Fallback("php", true);
            var mariadb = Binary(PackageLayout.Relative.MariaDbExe, true) ?? Fallback("mariadb", true);
            var pmaFolder = selectedPhp == null ? null : PhpMyAdminInstallations.Select(folder, selectedPhp.Branch);
            var pma = (pmaFolder == null ? ReadPhpMyAdminVersion(folder) : ReadPhpMyAdminFolder(pmaFolder)) ?? Fallback("pma", false);
            var vc = Binary(PackageLayout.Relative.ApacheBin + "/vcruntime140.dll", false)
                ?? Binary(PackageLayout.Relative.Php + "/vcruntime140.dll", false)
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

        public static string ReadPhpMyAdminVersion(string folder) => ReadPhpMyAdminFolder(new PackageLayout(folder).PhpMyAdminDir);

        public static string ReadPhpMyAdminFolder(string pmaDir)
        {
            if (!Directory.Exists(pmaDir)) return null;

            // 1. RELEASE-DATE-<version> file shipped in phpMyAdmin releases.
            // If multiple remain after an overwrite-extract, pick the highest valid semver; ignore sidecars like .txt/.bak.
            const string prefix = "RELEASE-DATE-";
            try
            {
                string best = null;
                foreach (var file in Directory.EnumerateFiles(pmaDir, prefix + "*"))
                {
                    var name = Path.GetFileName(file);
                    if (name == null || !name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    var candidate = name.Substring(prefix.Length).Trim();
                    if (!StrictReleaseVersion.IsMatch(candidate)) continue;
                    if (best == null || CompareVersions(candidate, best) > 0) best = candidate;
                }
                if (best != null) return best;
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

        private static Dictionary<string, string> ReadBuildInfo(PackageLayout layout, out string vc)
        {
            var versions = new Dictionary<string, string>(StringComparer.Ordinal);
            vc = null;
            var path = layout.At(PackageLayout.Relative.BuildInfo);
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

        public static string NormalizeVersion(string raw, bool trimTrailingZeroFourthPart)
        {
            var cleaned = Normalize(raw);
            if (cleaned == null || !trimTrailingZeroFourthPart) return cleaned;
            var m = FourPartTrailingZero.Match(cleaned);
            return m.Success ? m.Groups[1].Value : cleaned;
        }

        public static int CompareVersions(string left, string right)
        {
            var ml = StrictReleaseVersion.Match(left ?? string.Empty);
            var mr = StrictReleaseVersion.Match(right ?? string.Empty);
            if (!ml.Success && !mr.Success) return string.CompareOrdinal(left, right);
            if (!ml.Success) return -1;
            if (!mr.Success) return 1;

            for (int i = 1; i <= 3; i++)
            {
                int a = int.Parse(ml.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture);
                int b = int.Parse(mr.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (a != b) return a.CompareTo(b);
            }

            string preL = ml.Groups[4].Value;
            string preR = mr.Groups[4].Value;
            if (preL.Length == 0 && preR.Length == 0) return 0;
            if (preL.Length == 0) return 1;  // Final release > pre-release
            if (preR.Length == 0) return -1;

            var segL = preL.Split('.');
            var segR = preR.Split('.');
            int len = Math.Min(segL.Length, segR.Length);
            for (int i = 0; i < len; i++)
            {
                bool numL = int.TryParse(segL[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int nl);
                bool numR = int.TryParse(segR[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int nr);
                int cmp = (numL && numR) ? nl.CompareTo(nr) : string.Compare(segL[i], segR[i], StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp;
            }
            return segL.Length.CompareTo(segR.Length);
        }
    }
}
