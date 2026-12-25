using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    public enum PhpProblem { None, Not64Bit, NotThreadSafe, Incomplete, Nested, MissingRuntime }

    public sealed class PhpInstallation
    {
        public PhpInstallation(string folder, string version, string module, PhpProblem problem, string detail, int machine = 0)
        {
            Folder = folder;
            Version = version;
            Branch = PhpInstallations.BranchOf(version);
            Module = module;
            Problem = problem;
            Detail = detail;
            Architecture = machine == PeFile.MachineX64 ? "x64" : machine == PeFile.MachineX86 ? "x86" : null;
        }

        public string Folder { get; }
        public string FolderName => Path.GetFileName(Folder);
        public string Version { get; }
        public string Branch { get; }
        public string Architecture { get; } // Read from php.exe; null when it is neither x64 nor x86.
        public string VersionLabel => Architecture == null ? Version : Version + " " + Architecture;
        public string Module { get; }
        public PhpProblem Problem { get; }
        public string Detail { get; } // The missing file, runtime or nested folder behind the problem.
        public bool Usable => Problem == PhpProblem.None;
        // SimpleWAMP packages name their own libraries for Apache; an upstream archive does not.
        public bool HasApacheConfiguration => File.Exists(Path.Combine(Folder, "httpd-php.conf"));
        public bool IsPackage => File.Exists(Path.Combine(Folder, "simplewamp-component.json"));
        public string ApacheModuleName => Module.StartsWith("php5", StringComparison.OrdinalIgnoreCase) ? "php5_module"
            : Module.StartsWith("php7", StringComparison.OrdinalIgnoreCase) ? "php7_module" : "php_module";
    }

    // Finds PHP by content. Folder names carry no meaning, because users may name a folder anything.
    public static class PhpInstallations
    {
        private static readonly Regex ApacheModule = new Regex(@"\Aphp\d*apache2_4\.dll\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ThreadSafeCore = new Regex(@"\Aphp\dts\.dll\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OtherCore = new Regex(@"\Aphp\d\.dll\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OldRuntime = new Regex(@"\Amsvcr\d+\.dll\z", RegexOptions.CultureInvariant);
        private static readonly Regex VersionStart = new Regex(@"\A(\d+)\.(\d+)", RegexOptions.CultureInvariant);

        public static IReadOnlyList<PhpInstallation> Scan(string packageFolder, Func<string, string> readBinaryVersion,
            Func<string, bool> systemHasLibrary = null)
        {
            var found = new List<PhpInstallation>();
            foreach (var folder in Folders(new PackageLayout(packageFolder).ComponentsDir))
            {
                if (File.Exists(Path.Combine(folder, "php.exe")))
                {
                    found.Add(Inspect(folder, readBinaryVersion, systemHasLibrary));
                    continue;
                }
                var nested = Folders(folder).FirstOrDefault(child => File.Exists(Path.Combine(child, "php.exe")));
                if (nested != null)
                    found.Add(new PhpInstallation(folder, ReadVersion(nested, readBinaryVersion), null, PhpProblem.Nested, Path.GetFileName(nested),
                        PeFile.Machine(Path.Combine(nested, "php.exe"))));
            }
            return found.OrderByDescending(php => php.Version, VersionOrder.Instance)
                .ThenBy(php => php.FolderName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // The newest usable build of every branch, newest branch first.
        public static IReadOnlyList<PhpInstallation> Selectable(IEnumerable<PhpInstallation> all) =>
            all.Where(php => php.Usable).GroupBy(php => php.Branch, StringComparer.Ordinal).Select(branch => branch.First()).ToList();

        // Usable builds hidden behind a newer one of the same branch.
        public static IReadOnlyList<PhpInstallation> Shadowed(IEnumerable<PhpInstallation> all) =>
            all.Where(php => php.Usable).GroupBy(php => php.Branch, StringComparer.Ordinal).SelectMany(branch => branch.Skip(1)).ToList();

        // A missing branch falls back to the newest usable PHP, so removing a folder by hand never blocks the server.
        public static PhpInstallation Select(IEnumerable<PhpInstallation> all, string branch)
        {
            var usable = Selectable(all);
            return usable.FirstOrDefault(php => php.Branch == branch) ?? usable.FirstOrDefault();
        }

        public static string BranchOf(string version)
        {
            var match = VersionStart.Match(version ?? string.Empty);
            return match.Success ? match.Groups[1].Value + "." + match.Groups[2].Value : null;
        }

        private static PhpInstallation Inspect(string folder, Func<string, string> readBinaryVersion, Func<string, bool> systemHasLibrary)
        {
            var version = ReadVersion(folder, readBinaryVersion);
            var libraries = FileNames(folder, "*.dll");
            var module = libraries.FirstOrDefault(name => ApacheModule.IsMatch(name));
            var core = libraries.FirstOrDefault(name => ThreadSafeCore.IsMatch(name));
            int machine = PeFile.Machine(Path.Combine(folder, "php.exe"));
            PhpInstallation Result(PhpProblem problem, string detail) => new PhpInstallation(folder, version, module, problem, detail, machine);

            if (machine != 0 && machine != PeFile.MachineX64) return Result(PhpProblem.Not64Bit, null);
            if (core == null && libraries.Any(name => OtherCore.IsMatch(name))) return Result(PhpProblem.NotThreadSafe, null);
            if (machine == 0 || version == null || BranchOf(version) == null) return Result(PhpProblem.Incomplete, "php.exe");
            if (core == null) return Result(PhpProblem.Incomplete, "php" + version[0] + "ts.dll");
            if (module == null) return Result(PhpProblem.Incomplete, "php" + version[0] + "apache2_4.dll");
            if (!Directory.Exists(Path.Combine(folder, "ext"))) return Result(PhpProblem.Incomplete, "ext");

            // PHP 5 needs an older Visual C++ runtime than the one bundled with Apache.
            if (version[0] == '5')
            {
                var runtime = PeFile.Imports(Path.Combine(folder, core)).FirstOrDefault(name => OldRuntime.IsMatch(name));
                if (runtime != null && !libraries.Contains(runtime, StringComparer.OrdinalIgnoreCase) && systemHasLibrary?.Invoke(runtime) != true)
                    return Result(PhpProblem.MissingRuntime, runtime);
            }
            return Result(PhpProblem.None, null);
        }

        private static string ReadVersion(string folder, Func<string, string> readBinaryVersion)
        {
            try { return ComponentVersions.NormalizeVersion(readBinaryVersion?.Invoke(Path.Combine(folder, "php.exe")), true); }
            catch (Exception e) when (Configuration.IsIoError(e)) { return null; }
        }

        internal static IReadOnlyList<string> Folders(string parent)
        {
            try
            {
                return Directory.Exists(parent)
                    ? Directory.GetDirectories(parent).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>();
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { return Array.Empty<string>(); }
        }

        internal static IReadOnlyList<string> FileNames(string folder, string pattern)
        {
            try
            {
                return Directory.Exists(folder)
                    ? Directory.GetFiles(folder, pattern).Select(Path.GetFileName).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray()
                    : Array.Empty<string>();
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { return Array.Empty<string>(); }
        }

        private sealed class VersionOrder : IComparer<string>
        {
            internal static readonly VersionOrder Instance = new VersionOrder();
            public int Compare(string left, string right) => ComponentVersions.CompareVersions(left, right);
        }
    }

    // Apache does not search the PHP folder for libraries, so they are loaded by name, dependencies first.
    public static class PhpApacheConfiguration
    {
        private static readonly Regex BundledRuntime = new Regex(@"\A(?:vcruntime140(?:_1)?|msvcp140)\.dll\z", RegexOptions.CultureInvariant);

        // For upstream archives: the same content as httpd-php.conf of a SimpleWAMP package.
        public static string Create(PhpInstallation php, IEnumerable<string> extensions)
        {
            var available = PhpInstallations.FileNames(php.Folder, "*.dll").ToDictionary(name => name.ToLowerInvariant(), StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new List<string>();
            VisitImports(Path.Combine(php.Folder, php.Module));
            foreach (var extension in extensions)
                VisitImports(Path.Combine(php.Folder, "ext", "php_" + extension + ".dll"));

            var lines = new List<string> { "# Generated by SimpleWAMP.exe for " + php.FolderName };
            lines.AddRange(ordered.Select(name => "LoadFile \"${PHP_DIR}/" + name + "\""));
            lines.Add("LoadModule " + php.ApacheModuleName + " \"${PHP_DIR}/" + php.Module + "\"");
            return string.Join("\n", lines) + "\n";

            void VisitImports(string path)
            {
                foreach (var import in PeFile.Imports(path))
                {
                    if (!available.TryGetValue(import, out var name) || !visited.Add(import) || BundledRuntime.IsMatch(import)) continue;
                    VisitImports(Path.Combine(php.Folder, name));
                    // Loading the module brings in the PHP core itself.
                    if (!Regex.IsMatch(import, @"\Aphp\dts\.dll\z")) ordered.Add(name);
                }
            }
        }

        // Extensions from the shared php.ini that this build really has; the others are built in or do not exist there.
        public static IReadOnlyList<string> AvailableExtensions(PhpInstallation php, IEnumerable<string> requested)
        {
            var files = new HashSet<string>(PhpInstallations.FileNames(Path.Combine(php.Folder, "ext"), "php_*.dll"), StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (var name in requested)
            {
                var actual = files.Contains("php_" + name + ".dll") ? name
                    : name == "gd" && files.Contains("php_gd2.dll") ? "gd2" : null; // Renamed in PHP 8.0.
                if (actual != null && !result.Contains(actual)) result.Add(actual);
            }
            return result;
        }
    }
}
