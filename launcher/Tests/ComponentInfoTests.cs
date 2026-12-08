using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class ComponentInfoTests
    {
        [Fact]
        public void RealFileVersionsOverrideStaleBuildInfoAndReflectManualSwap()
        {
            using var pkg = new TempPackage();
            pkg.Write("BUILD-INFO.txt", "apache 2.4.70\nphp 8.4.27\nmariadb 11.4.13\npma 5.2.2\nVC++ runtime (app-local): 14.40.0.0\n");
            pkg.Write("apache2/bin/httpd.exe", "bin");
            pkg.Write("php/php.exe", "bin");
            pkg.Write("mysql/bin/mariadbd.exe", "bin");
            pkg.Write("apache2/bin/vcruntime140.dll", "bin");
            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.3", "release");

            var peVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [pkg.PathFor("apache2/bin/httpd.exe")] = "2.4.71",
                [pkg.PathFor("php/php.exe")] = "8.4.28",
                [pkg.PathFor("mysql/bin/mariadbd.exe")] = "11.4.14",
                [pkg.PathFor("apache2/bin/vcruntime140.dll")] = "14.52.37029.0"
            };
            string ReadPe(string path) => peVersions.TryGetValue(path, out var v) ? v : null;

            var before = ComponentVersions.Read(pkg.Folder, ReadPe).ToDictionary(k => k.Key, v => v.Value);
            Assert.Equal("2.4.71", before["Apache"]);
            Assert.Equal("8.4.28", before["PHP"]);
            Assert.Equal("11.4.14", before["MariaDB"]);
            Assert.Equal("5.2.3", before["phpMyAdmin"]);
            Assert.Equal("14.52.37029.0", before["VC++ runtime"]);

            // Simulate manual PHP swap to 8.4.29 without touching BUILD-INFO.txt.
            peVersions[pkg.PathFor("php/php.exe")] = "8.4.29";
            var after = ComponentVersions.Read(pkg.Folder, ReadPe).ToDictionary(k => k.Key, v => v.Value);
            Assert.Equal("8.4.29", after["PHP"]);
        }

        [Fact]
        public void PhpMyAdminVersionUsesReleaseDateThenVersionPhpThenPackageJsonThenBuildInfo()
        {
            using var pkg = new TempPackage();
            pkg.Write("BUILD-INFO.txt", "pma 5.2.0\n");
            Assert.Equal("5.2.0", ComponentVersions.Read(pkg.Folder, _ => null).Single(x => x.Key == "phpMyAdmin").Value);

            pkg.Write("phpmyadmin/package.json", "{\"name\":\"phpmyadmin\",\"version\":\"5.2.1\"}");
            Assert.Equal("5.2.1", ComponentVersions.Read(pkg.Folder, _ => null).Single(x => x.Key == "phpMyAdmin").Value);

            pkg.Write("phpmyadmin/libraries/classes/Version.php", "<?php class Version { public const VERSION = '5.2.2'; }");
            Assert.Equal("5.2.2", ComponentVersions.Read(pkg.Folder, _ => null).Single(x => x.Key == "phpMyAdmin").Value);

            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.3", "2026-01-01");
            Assert.Equal("5.2.3", ComponentVersions.Read(pkg.Folder, _ => null).Single(x => x.Key == "phpMyAdmin").Value);
        }

        [Fact]
        public void FallsBackToPhpVcRuntimeAndBuildInfoWhenFilesMissing()
        {
            using var pkg = new TempPackage();
            pkg.Write("BUILD-INFO.txt", "apache 2.4.71\nphp 8.4.28\nmariadb 11.4.14\npma 5.2.3\nVC++ runtime (app-local): 14.50.1.0\n");
            pkg.Write("php/vcruntime140.dll", "bin");

            var result = ComponentVersions.Read(pkg.Folder, p => p.EndsWith("vcruntime140.dll") ? "14, 52, 0, 1" : null)
                .ToDictionary(k => k.Key, v => v.Value);
            Assert.Equal("2.4.71", result["Apache"]);
            Assert.Equal("14.52.0.1", result["VC++ runtime"]);
        }

        [Fact]
        public void PackageValidatorPassesCompletePackageAndListsEveryMissingComponent()
        {
            using var pkg = new TempPackage();
            var missingAll = PackageValidator.Check(pkg.Folder);
            Assert.Equal(5, missingAll.Count);
            var cs = Localizer.Load(AppContext.BaseDirectory, "cs");
            var en = Localizer.Load(AppContext.BaseDirectory, "en");
            var csMsg = PackageValidator.FormatMessage(missingAll, cs);
            var enMsg = PackageValidator.FormatMessage(missingAll, en);
            Assert.Contains("apache2/bin/httpd.exe", csMsg);
            Assert.Contains("php/ext", csMsg);
            Assert.Contains("GUIDE.cs.md", csMsg);
            Assert.Contains("mysql/bin/mariadbd.exe", enMsg);
            Assert.Contains("phpmyadmin/index.php", enMsg);
            Assert.Contains("GUIDE.md", enMsg);

            pkg.Write("apache2/bin/httpd.exe", "bin");
            pkg.Write("php/php.exe", "bin");
            Directory.CreateDirectory(pkg.PathFor("php/ext"));
            pkg.Write("mysql/bin/mariadbd.exe", "bin");
            pkg.Write("phpmyadmin/index.php", "<?php");
            Assert.Empty(PackageValidator.Check(pkg.Folder));
        }

        [Fact]
        public void MultiplePhpMyAdminReleaseDateFilesPickHighestByNumericVersion()
        {
            using var pkg = new TempPackage();
            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.2", "old");
            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.10", "new");
            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.9", "mid");
            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.10-rc1", "rc");

            Assert.Equal("5.2.10", ComponentVersions.ReadPhpMyAdminVersion(pkg.Folder));
        }

        [Fact]
        public void ReleaseDateSidecarFilesAreIgnoredInFavorOfRealVersion()
        {
            using var pkg = new TempPackage();
            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.1.txt", "sidecar");
            pkg.Write("phpmyadmin/RELEASE-DATE-9.9.9.bak", "backup");
            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.3 (copy)", "copy");
            pkg.Write("phpmyadmin/libraries/classes/Version.php", "<?php class Version { public const VERSION = '5.2.4'; }");

            Assert.Equal("5.2.4", ComponentVersions.ReadPhpMyAdminVersion(pkg.Folder));

            pkg.Write("phpmyadmin/RELEASE-DATE-5.2.5", "real");
            Assert.Equal("5.2.5", ComponentVersions.ReadPhpMyAdminVersion(pkg.Folder));
        }

        [Fact]
        public void TrimsTrailingZeroFourthPartForServerComponentsButKeepsNonZeroAndVcRuntime()
        {
            using var pkg = new TempPackage();
            pkg.Write("apache2/bin/httpd.exe", "bin");
            pkg.Write("php/php.exe", "bin");
            pkg.Write("mysql/bin/mariadbd.exe", "bin");
            pkg.Write("apache2/bin/vcruntime140.dll", "bin");

            var pe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [pkg.PathFor("apache2/bin/httpd.exe")] = "2.4.71.0",
                [pkg.PathFor("php/php.exe")] = "8.4.28.2",
                [pkg.PathFor("mysql/bin/mariadbd.exe")] = "11.4.14.0",
                [pkg.PathFor("apache2/bin/vcruntime140.dll")] = "14.52.37029.0"
            };
            var result = ComponentVersions.Read(pkg.Folder, p => pe.TryGetValue(p, out var v) ? v : null)
                .ToDictionary(k => k.Key, v => v.Value);

            Assert.Equal("2.4.71", result["Apache"]);
            Assert.Equal("8.4.28.2", result["PHP"]);
            Assert.Equal("11.4.14", result["MariaDB"]);
            Assert.Equal("14.52.37029.0", result["VC++ runtime"]);
        }
    }
}
