using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PhpInstallationsTests
    {
        // A minimal PE32+ image: one section holding the import table.
        internal static byte[] Pe(int machine, params string[] imports)
        {
            var data = new byte[0x1000];
            void Put(int offset, byte[] value) => value.CopyTo(data, offset);
            data[0] = (byte)'M'; data[1] = (byte)'Z';
            Put(0x3C, BitConverter.GetBytes(0x80));
            Put(0x80, BitConverter.GetBytes(0x4550));
            Put(0x84, BitConverter.GetBytes((ushort)machine));
            Put(0x86, BitConverter.GetBytes((ushort)1));
            Put(0x94, BitConverter.GetBytes((ushort)240));
            Put(0x98, BitConverter.GetBytes((ushort)0x20B));
            if (imports.Length > 0) Put(0x98 + 112 + 8, BitConverter.GetBytes(0x1000));
            int section = 0x98 + 240;
            Put(section + 8, BitConverter.GetBytes(0xC00));
            Put(section + 12, BitConverter.GetBytes(0x1000));
            Put(section + 16, BitConverter.GetBytes(0xC00));
            Put(section + 20, BitConverter.GetBytes(0x400));
            int name = 0x400;
            for (int i = 0; i < imports.Length; i++)
            {
                Put(0x400 + i * 20 + 12, BitConverter.GetBytes(0x1000 + name));
                Put(0x400 + name, Encoding.ASCII.GetBytes(imports[i]));
                name += imports[i].Length + 1;
            }
            return data;
        }

        private readonly Dictionary<string, string> versions = new Dictionary<string, string>();

        private void AddPhp(TempPackage pkg, string folder, string version, int machine = PeFile.MachineX64, string skip = null, string[] core = null)
        {
            char major = version[0];
            var root = pkg.PathFor("components/" + folder);
            Directory.CreateDirectory(Path.Combine(root, "ext"));
            void Add(string name, params string[] imports)
            {
                if (name != skip) File.WriteAllBytes(Path.Combine(root, name), Pe(machine, imports));
            }
            Add("php.exe");
            Add("php" + major + "ts.dll", core ?? new[] { "KERNEL32.dll", "VCRUNTIME140.dll" });
            Add("php" + major + "apache2_4.dll", "php" + major + "ts.dll", "libhttpd.dll");
            versions[Path.Combine(root, "php.exe")] = version;
        }

        private IReadOnlyList<PhpInstallation> Scan(TempPackage pkg, Func<string, bool> system = null) =>
            PhpInstallations.Scan(pkg.Folder, path => versions.TryGetValue(path, out var v) ? v : null, system);

        [Fact]
        public void PhpIsFoundInAnyFolderAndNamedByItsFiles()
        {
            using var pkg = new TempPackage();
            AddPhp(pkg, "php-8.6", "7.4.33");
            AddPhp(pkg, "Moje staré PHP", "5.6.40.0", core: new[] { "MSVCR110.dll" });
            AddPhp(pkg, "php", "8.4.29");
            pkg.Write("components/apache2/bin/httpd.exe", "x");
            pkg.Write("components/phpmyadmin/index.php", "x");
            var all = Scan(pkg, name => name == "msvcr110.dll");
            Assert.Equal(new[] { "8.4.29|php", "7.4.33|php-8.6", "5.6.40|Moje staré PHP" }, all.Select(p => p.Version + "|" + p.FolderName));
            Assert.All(all, p => Assert.True(p.Usable));
            Assert.Equal(new[] { "php_module", "php7_module", "php5_module" }, all.Select(p => p.ApacheModuleName));
            Assert.Equal("7.4", PhpInstallations.Select(all, "7.4").Branch);
            Assert.Equal("8.4", PhpInstallations.Select(all, "8.6").Branch);
            Assert.Null(PhpInstallations.Select(new PhpInstallation[0], "8.4"));
        }

        [Fact]
        public void NewerBuildOfOneBranchWinsNumerically()
        {
            using var pkg = new TempPackage();
            AddPhp(pkg, "a", "8.4.9");
            AddPhp(pkg, "b", "8.4.30");
            var all = Scan(pkg);
            Assert.Equal("8.4.30", Assert.Single(PhpInstallations.Selectable(all)).Version);
            Assert.Equal("a", Assert.Single(PhpInstallations.Shadowed(all)).FolderName);
        }

        [Theory]
        [InlineData("php.exe", 0x14C, PhpProblem.Not64Bit, null)]
        [InlineData("php8ts.dll", PeFile.MachineX64, PhpProblem.Incomplete, "php8ts.dll")]
        [InlineData("php8apache2_4.dll", PeFile.MachineX64, PhpProblem.Incomplete, "php8apache2_4.dll")]
        public void UnsuitableBuildsSayWhy(string skip, int machine, PhpProblem problem, string detail)
        {
            using var pkg = new TempPackage();
            AddPhp(pkg, "php", "8.4.29", machine, machine == PeFile.MachineX64 ? skip : null);
            var php = Assert.Single(Scan(pkg));
            Assert.Equal((problem, detail), (php.Problem, php.Detail));
            Assert.Empty(PhpInstallations.Selectable(new[] { php }));
        }

        [Fact]
        public void NonThreadSafeNestedDamagedAndRuntimelessBuildsAreExplained()
        {
            using var pkg = new TempPackage();
            AddPhp(pkg, "nts", "8.4.29", skip: "php8ts.dll");
            File.WriteAllBytes(pkg.PathFor("components/nts/php8.dll"), Pe(PeFile.MachineX64));
            AddPhp(pkg, "outer/php-8.3.38", "8.3.38");
            AddPhp(pkg, "old", "5.6.40", core: new[] { "MSVCR110.dll" });
            pkg.Write("components/broken/php.exe", "MZ");
            var all = Scan(pkg, _ => false).ToDictionary(p => p.FolderName);
            Assert.Equal(PhpProblem.NotThreadSafe, all["nts"].Problem);
            Assert.Equal((PhpProblem.Nested, "php-8.3.38"), (all["outer"].Problem, all["outer"].Detail));
            Assert.Equal((PhpProblem.MissingRuntime, "msvcr110.dll"), (all["old"].Problem, all["old"].Detail));
            Assert.Equal((PhpProblem.Incomplete, "php.exe"), (all["broken"].Problem, all["broken"].Detail));
        }

        [Fact]
        public void ApacheLoadsTheLibrariesOfAnUpstreamArchiveDependenciesFirst()
        {
            using var pkg = new TempPackage();
            AddPhp(pkg, "php", "5.6.40", core: new[] { "MSVCR110.dll", "KERNEL32.dll" });
            void Library(string name, params string[] imports) =>
                File.WriteAllBytes(pkg.PathFor("components/php/" + name), Pe(PeFile.MachineX64, imports));
            Library("msvcr110.dll");
            Library("vcruntime140.dll");
            Library("libeay32.dll", "MSVCR110.dll");
            Library("ssleay32.dll", "LIBEAY32.dll", "MSVCR110.dll");
            Library("icuuc99.dll");
            Library("ext/php_curl.dll", "SSLEAY32.dll", "LIBEAY32.dll", "VCRUNTIME140.dll", "php5ts.dll");
            Library("ext/php_gd2.dll", "php5ts.dll");
            Library("ext/php_intl.dll", "ICUUC99.dll");
            var php = Assert.Single(Scan(pkg));
            var extensions = PhpApacheConfiguration.AvailableExtensions(php, new[] { "curl", "gd", "zip" });
            Assert.Equal(new[] { "curl", "gd2" }, extensions);
            Assert.Equal(new[]
            {
                "LoadFile \"${PHP_DIR}/msvcr110.dll\"", "LoadFile \"${PHP_DIR}/libeay32.dll\"", "LoadFile \"${PHP_DIR}/ssleay32.dll\"",
                "LoadModule php5_module \"${PHP_DIR}/php5apache2_4.dll\""
            }, PhpApacheConfiguration.Create(php, extensions).Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1));
        }
    }
}
