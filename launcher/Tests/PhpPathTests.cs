using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PhpPathTests
    {
        [Theory]
        [InlineData(@"C:\Users\Public\Documents\SimpleWAMP R2 test", false)]
        [InlineData(@"C:\Složka Čeština\SimpleWAMP", true)]
        [InlineData(@"C:\日本語\SimpleWAMP", true)]
        [InlineData(@"C:\SLOZKA~1\SimpleWAMP", false)]
        public void OnlyNonAsciiPathsNeedAnAlias(string path, bool required)
        {
            Assert.Equal(required, Configuration.NeedsPhpShortPath(path));
        }

        [Theory]
        [InlineData(@"C:\Path with spaces", null, null, null, 0, 0)]
        [InlineData(@"C:\Složka Čeština", @"C:\SLOZKA~1", @"C:\Links\package", @"C:\SLOZKA~1", 1, 0)]
        [InlineData(@"C:\Složka Čeština", @"C:\Složka Čeština", @"C:\Links\package", @"C:\Links\package", 1, 1)]
        [InlineData(@"C:\Složka Čeština", null, @"C:\Links\package", @"C:\Links\package", 1, 1)]
        [InlineData(@"C:\Složka Čeština", "", "", null, 1, 1)]
        [InlineData(@"C:\Složka Čeština", null, @"C:\Liňky\package", null, 1, 1)]
        [InlineData(@"C:\Složka Čeština", null, null, null, 1, 1)]
        public void PhpFolderSelectionOnlyUsesAvailableAsciiAliasesInOrder(string folder, string shortPath,
            string junction, string expected, int shortCalls, int junctionCalls)
        {
            int triedShort = 0, triedJunction = 0;
            Assert.Equal(expected, Configuration.SelectPhpFolder(folder,
                () => { ++triedShort; return shortPath; }, () => { ++triedJunction; return junction; }));
            Assert.Equal(shortCalls, triedShort);
            Assert.Equal(junctionCalls, triedJunction);
        }

        [Fact]
        public void UnavailableAliasKeepsOriginalUtf8Configurations()
        {
            using var pkg = new TempPackage();
            var folder = pkg.PathFor("Složka Čeština");
            Directory.CreateDirectory(Path.Combine(folder, "settings"));
            var settings = new LauncherSettings();
            var alias = Configuration.SelectPhpFolder(folder, () => null, () => null);
            var templates = new[]
            {
                ("httpd.conf", "apache2/conf/httpd.conf", "ServerRoot \"{path}/apache2\"\nDocumentRoot \"{rootdir}\"\nPHPIniDir \"{path}/php\"\n", settings.ApachePort),
                ("my.ini", "mysql/my.ini", "datadir=\"{path}/mysql/data\"\nport={port}\n", settings.MariaDbPort),
                ("php.ini", "php/php.ini", "extension_dir=\"{path}/php/ext\"\n", settings.ApachePort)
            };
            foreach (var (name, _, template, _) in templates)
                File.WriteAllText(Path.Combine(folder, "settings", name), template);

            Configuration.Generate(folder, settings, phpFolder: alias);

            foreach (var (_, dest, template, port) in templates)
                Assert.Equal(System.Text.Encoding.UTF8.GetBytes(Configuration.Render(template, folder, settings, port)),
                    File.ReadAllBytes(Path.Combine(folder, dest)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PhpAliasDoesNotChangeApacheRootsOrMariaDbPaths(bool save)
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/httpd.conf", "ServerRoot \"{path}/apache2\"\nDocumentRoot \"{rootdir}\"\nPHPIniDir \"{path}/php\"\nLoadFile \"{path}/php/php8ts.dll\"\n");
            pkg.Write("settings/php.ini", "extension_dir = \"{path}/php/ext\"\nerror_log = \"{path}/apache2/logs/php_error.log\"\nsession.save_path = \"{path}/tmp\"\n");
            pkg.Write("settings/my.ini", "datadir={path}/mysql/data");
            var settings = new LauncherSettings();
            const string shortPath = @"C:\{port}\SLOZKA~1"; // A literal folder name stays literal in both configs.
            if (save) Configuration.Save(pkg.Folder, settings, phpFolder: shortPath);
            else Configuration.Generate(pkg.Folder, settings, phpFolder: shortPath);
            var original = pkg.Folder.Replace('\\', '/').TrimEnd('/');
            var apache = File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf"));
            Assert.Contains($"ServerRoot \"{original}/apache2\"", apache);
            Assert.Contains($"DocumentRoot \"{original}/root\"", apache);
            Assert.Contains("PHPIniDir \"C:/{port}/SLOZKA~1/php\"", apache);
            Assert.Contains($"LoadFile \"{original}/php/php8ts.dll\"", apache);
            var php = File.ReadAllText(pkg.PathFor("php/php.ini"));
            Assert.Contains("C:/{port}/SLOZKA~1/php/ext", php);
            Assert.Contains("C:/{port}/SLOZKA~1/apache2/logs/php_error.log", php);
            Assert.Contains("C:/{port}/SLOZKA~1/tmp", php);
            Assert.Equal($"datadir={original}/mysql/data", File.ReadAllText(pkg.PathFor("mysql/my.ini")));
        }
    }
}
