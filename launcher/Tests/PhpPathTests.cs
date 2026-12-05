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
