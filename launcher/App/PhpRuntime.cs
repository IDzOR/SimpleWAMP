using System;
using System.Collections.Generic;
using System.IO;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    // Installed PHP builds and the ASCII paths they need. Lives until Apache has stopped.
    internal sealed class PhpRuntime : IDisposable
    {
        private readonly string folder;
        private readonly LauncherLog log;
        private readonly PhpPath package;
        private readonly Dictionary<string, PhpPath> folderAliases = new Dictionary<string, PhpPath>(StringComparer.OrdinalIgnoreCase);

        internal PhpRuntime(string folder, LauncherLog log)
        {
            this.folder = folder;
            this.log = log;
            package = new PhpPath(folder, log);
        }

        internal string PackageAlias => package.Alias;
        internal bool AliasUnavailable => package.Unavailable;

        internal IReadOnlyList<PhpInstallation> Scan() => Scan(folder);

        internal static IReadOnlyList<PhpInstallation> Scan(string folder) =>
            PhpInstallations.Scan(folder, PackageVersions.ReadPeVersion, name => File.Exists(Path.Combine(Environment.SystemDirectory, name)));

        // Null only when no usable PHP is installed.
        internal PhpEnvironment Resolve(string branch)
        {
            var php = PhpInstallations.Select(Scan(), branch);
            return php == null ? null : new PhpEnvironment(folder, php, AliasOf(php));
        }

        private string AliasOf(PhpInstallation php)
        {
            // Half-aliased settings would only blur the warning shown for the whole package.
            if (package.Unavailable || !Configuration.NeedsPhpShortPath(php.Folder)) return null;
            if (package.Alias != null && !Configuration.NeedsPhpShortPath(php.FolderName))
                return Path.Combine(package.Alias, PackageLayout.Relative.Components, php.FolderName);
            if (!folderAliases.TryGetValue(php.Folder, out var alias))
                folderAliases.Add(php.Folder, alias = new PhpPath(php.Folder, log));
            return alias.Alias;
        }

        public void Dispose()
        {
            foreach (var alias in folderAliases.Values) alias.Dispose();
            package.Dispose();
        }
    }
}
