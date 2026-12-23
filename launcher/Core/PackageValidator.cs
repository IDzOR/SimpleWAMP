using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimpleWamp.Core
{
    public sealed class MissingComponent
    {
        public MissingComponent(string component, string relativePath)
        {
            Component = component;
            RelativePath = relativePath;
        }

        public string Component { get; }
        public string RelativePath { get; }
    }

    // Startup sanity check for manual component swap support: reports missing required files cleanly instead of crashing.
    public static class PackageValidator
    {
        public static IReadOnlyList<MissingComponent> Check(string folder, IReadOnlyList<PhpInstallation> php = null)
        {
            var layout = new PackageLayout(folder);
            var missing = new List<MissingComponent>();
            CheckFile("Apache", PackageLayout.Relative.ApacheExe);
            // PHP may be in any component folder. Without a scan result, check the default one.
            if (php == null)
            {
                CheckFile("PHP", PackageLayout.Relative.PhpExe);
                CheckDirectory("PHP", PackageLayout.Relative.PhpExt);
            }
            else if (!php.Any(item => item.Usable))
            {
                var broken = php.FirstOrDefault(item => item.Problem == PhpProblem.Incomplete);
                missing.Add(new MissingComponent("PHP", broken == null ? PackageLayout.Relative.PhpExe
                    : PackageLayout.Relative.Components + "/" + broken.FolderName + "/" + broken.Detail));
            }
            CheckFile("MariaDB", PackageLayout.Relative.MariaDbExe);
            var missingData = CheckServerData(folder, ServerKind.MariaDb);
            if (missingData != null) missing.Add(missingData);
            if (PhpMyAdminInstallations.Select(folder, null) == null) CheckFile("phpMyAdmin", PackageLayout.Relative.PhpMyAdminIndex);
            return missing;

            void CheckFile(string name, string relative)
            {
                if (!File.Exists(layout.At(relative)))
                    missing.Add(new MissingComponent(name, relative));
            }

            void CheckDirectory(string name, string relative)
            {
                if (!Directory.Exists(layout.At(relative)))
                    missing.Add(new MissingComponent(name, relative));
            }
        }

        public static bool BlocksLauncherStartup(MissingComponent issue, bool headless) =>
            headless || issue.RelativePath != PackageLayout.Relative.MariaDbSystemTables;

        public static MissingComponent CheckServerData(string folder, ServerKind kind)
        {
            var relative = PackageLayout.Relative.MariaDbSystemTables;
            return kind == ServerKind.MariaDb && !Directory.Exists(new PackageLayout(folder).At(relative))
                ? new MissingComponent("MariaDB", relative) : null;
        }

        public static string FormatMessage(IReadOnlyList<MissingComponent> missing, Localizer text)
        {
            var list = string.Join("; ", missing.Select(m => text.Format("ComponentMissing", m.Component, m.RelativePath)));
            return text.Format("MissingComponents", list);
        }
    }
}
