using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimpleWamp.Core
{
    // phpMyAdmin 5.2 needs PHP 7.2 or newer; 4.9 is the last series for PHP 5.5 to 7.x.
    public static class PhpMyAdminInstallations
    {
        public static string Select(string packageFolder, string phpBranch)
        {
            var found = PhpInstallations.Folders(new PackageLayout(packageFolder).ComponentsDir)
                .Where(folder => File.Exists(Path.Combine(folder, "index.php")))
                .Select(folder => new KeyValuePair<string, string>(folder, ComponentVersions.ReadPhpMyAdminFolder(folder)))
                .Where(item => item.Value != null && Supports(item.Value, phpBranch)).ToList();
            found.Sort((left, right) => ComponentVersions.CompareVersions(right.Value, left.Value));
            return found.Count == 0 ? null : found[0].Key;
        }

        public static bool NeedsOldSeries(string phpBranch) => Number(phpBranch) < 702;

        public static bool Supports(string version, string phpBranch)
        {
            int php = Number(phpBranch);
            if (php == 0) return true;
            return version.StartsWith("4.", StringComparison.Ordinal) ? php >= 505 && php < 800 : php >= 702;
        }

        private static int Number(string branch) =>
            Version.TryParse(branch ?? string.Empty, out var parsed) ? parsed.Major * 100 + parsed.Minor : 0;
    }
}
