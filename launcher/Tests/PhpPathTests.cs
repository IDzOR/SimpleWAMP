using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PhpPathTests
    {
        [Theory]
        [InlineData(@"C:\Users\Public\Documents\SimpleWAMP path test", false)]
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
            Directory.CreateDirectory(Path.Combine(folder, "app", "settings"));
            var settings = new LauncherSettings();
            var alias = Configuration.SelectPhpFolder(folder, () => null, () => null);
            var templates = new[]
            {
                ("httpd.conf", "components/apache2/conf/httpd.conf", "ServerRoot \"{path}/components/apache2\"\nDocumentRoot \"{rootdir}\"\nPHPIniDir \"{path}/components/php\"\n", settings.ApachePort),
                ("my.ini", "components/mysql/my.ini", "datadir=\"{path}/data/mysql\"\nport={port}\n", settings.MariaDbPort),
                ("php.ini", "components/php/php.ini", "extension_dir=\"{path}/components/php/ext\"\n", settings.ApachePort)
            };
            foreach (var (name, _, template, _) in templates)
                File.WriteAllText(Path.Combine(folder, "app", "settings", name), template);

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
            pkg.Write("app/settings/httpd.conf", "ServerRoot \"{path}/components/apache2\"\nDocumentRoot \"{rootdir}\"\nPHPIniDir \"{path}/components/php\"\nLoadFile \"{path}/components/php/php8ts.dll\"\n");
            pkg.Write("app/settings/php.ini", "extension_dir = \"{path}/components/php/ext\"\nerror_log = \"{path}/app/logs/php_error.log\"\nsession.save_path = \"{path}/app/tmp\"\n");
            pkg.Write("app/settings/my.ini", "datadir={path}/data/mysql");
            var settings = new LauncherSettings();
            const string shortPath = @"C:\{port}\SLOZKA~1"; // A literal folder name stays literal in both configs.
            if (save) Configuration.Save(pkg.Folder, settings, phpFolder: shortPath);
            else Configuration.Generate(pkg.Folder, settings, phpFolder: shortPath);
            var original = pkg.Folder.Replace('\\', '/').TrimEnd('/');
            var apache = File.ReadAllText(pkg.PathFor("components/apache2/conf/httpd.conf"));
            Assert.Contains($"ServerRoot \"{original}/components/apache2\"", apache);
            Assert.Contains($"DocumentRoot \"{original}/root\"", apache);
            Assert.Contains("PHPIniDir \"C:/{port}/SLOZKA~1/components/php\"", apache);
            Assert.Contains($"LoadFile \"{original}/components/php/php8ts.dll\"", apache);
            var php = File.ReadAllText(pkg.PathFor("components/php/php.ini"));
            Assert.Contains("C:/{port}/SLOZKA~1/components/php/ext", php);
            Assert.Contains("C:/{port}/SLOZKA~1/app/logs/php_error.log", php);
            Assert.Contains("C:/{port}/SLOZKA~1/app/tmp", php);
            Assert.Equal($"datadir={original}/data/mysql", File.ReadAllText(pkg.PathFor("components/mysql/my.ini")));
        }
    }
}
