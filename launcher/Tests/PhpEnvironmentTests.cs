using System.IO;
using System.Linq;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PhpEnvironmentTests
    {
        private const string Ini = "extension_dir = \"{php}/ext\"\ncurl.cainfo = \"{cacert}\"\nerror_log = \"{path}/app/logs/php_error.log\"\n"
            + ";extension=intl\nextension=curl\r\nextension=gd ; pictures\nextension=mysqli\nextension=zip\nzend_extension=xdebug\n";

        private static PhpInstallation Php(TempPackage pkg, string folder, string version, bool packaged, params string[] extensions)
        {
            char major = version[0];
            foreach (var name in new[] { "php.exe", "php" + major + "ts.dll", "php" + major + "apache2_4.dll" }.Concat(extensions.Select(e => "ext/php_" + e + ".dll")))
            {
                var path = pkg.PathFor("components/" + folder + "/" + name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, PhpInstallationsTests.Pe(PeFile.MachineX64));
            }
            if (packaged) pkg.Write("components/" + folder + "/httpd-php.conf", "original");
            return PhpInstallations.Scan(pkg.Folder, path => path == pkg.PathFor("components/" + folder + "/php.exe") ? version : null)
                .Single(php => php.FolderName == folder);
        }

        private static void Templates(TempPackage pkg)
        {
            pkg.Write("app/settings/httpd.conf", "Define PHP_DIR \"{php}\"\nInclude \"{phpconf}\"\nPHPIniDir \"{phpini}\"\nAlias /phpmyadmin \"{phpmyadmin}/\"\n");
            pkg.Write("app/settings/php.ini", Ini);
            pkg.Write("app/settings/my.ini", "{sqlmode}\n");
            pkg.Write("app/settings/cacert.pem", "certificates");
            pkg.Write("components/phpmyadmin/index.php", "");
            pkg.Write("components/phpmyadmin/RELEASE-DATE-5.2.3", "");
            pkg.Write("components/stary admin/index.php", "");
            pkg.Write("components/stary admin/RELEASE-DATE-4.9.11", "");
        }

        [Fact]
        public void PackagedPhpKeepsItsConfigurationInItsOwnFolder()
        {
            using var pkg = new TempPackage();
            Templates(pkg);
            var php = Php(pkg, "php-8.4", "8.4.29", true, "curl", "gd", "mysqli", "zip");
            Configuration.Generate(pkg.Folder, new LauncherSettings(), php: new PhpEnvironment(pkg.Folder, php));
            var path = pkg.Folder.Replace('\\', '/');
            Assert.Equal($"Define PHP_DIR \"{path}/components/php-8.4\"\nInclude \"{path}/components/php-8.4/httpd-php.conf\"\n"
                + $"PHPIniDir \"{path}/components/php-8.4\"\nAlias /phpmyadmin \"{path}/components/phpmyadmin/\"\n",
                File.ReadAllText(pkg.PathFor("components/apache2/conf/httpd.conf")));
            Assert.Equal("original", File.ReadAllText(pkg.PathFor("components/php-8.4/httpd-php.conf")));
            var ini = File.ReadAllText(pkg.PathFor("components/php-8.4/php.ini"));
            Assert.Contains($"extension_dir = \"{path}/components/php-8.4/ext\"\ncurl.cainfo = \"{path}/app/settings/cacert.pem\"", ini);
            Assert.Contains("\nextension=curl\r\nextension=gd\nextension=mysqli\nextension=zip\nzend_extension=xdebug\n", ini);
            Assert.False(Directory.Exists(pkg.PathFor("app/tmp/php")));
        }

        [Fact]
        public void UpstreamArchiveStaysUntouchedAndUsesNamesOfItsBranch()
        {
            using var pkg = new TempPackage();
            Templates(pkg);
            var php = Php(pkg, "Moje PHP", "5.6.40", false, "curl", "gd2", "mysqli", "mysql");
            var before = Directory.GetFiles(php.Folder, "*", SearchOption.AllDirectories).Length;
            Configuration.Generate(pkg.Folder, new LauncherSettings(), php: new PhpEnvironment(pkg.Folder, php));
            var path = pkg.Folder.Replace('\\', '/');
            Assert.Equal(before, Directory.GetFiles(php.Folder, "*", SearchOption.AllDirectories).Length);
            Assert.Equal($"Define PHP_DIR \"{path}/components/Moje PHP\"\nInclude \"{path}/app/tmp/php/httpd-php.conf\"\n"
                + $"PHPIniDir \"{path}/app/tmp/php\"\nAlias /phpmyadmin \"{path}/components/stary admin/\"\n",
                File.ReadAllText(pkg.PathFor("components/apache2/conf/httpd.conf")));
            Assert.Contains("LoadModule php5_module", File.ReadAllText(pkg.PathFor("app/tmp/php/httpd-php.conf")));
            var lines = File.ReadAllText(pkg.PathFor("app/tmp/php/php.ini")).Split('\n').Select(line => line.Trim()).ToArray();
            Assert.Equal(new[] { "extension=php_curl.dll", "extension=php_gd2.dll", "extension=php_mysqli.dll", "extension=php_mysql.dll" },
                lines.Where(line => line.StartsWith("extension=")));
            Assert.Contains("; not part of PHP 5.6: extension=zip", lines);
        }

        [Fact]
        public void OnlyFilesReadByPhpUseTheAsciiAliases()
        {
            using var pkg = new TempPackage();
            Templates(pkg);
            var php = Php(pkg, "složka", "8.4.29", true, "curl");
            Configuration.Generate(pkg.Folder, new LauncherSettings(), phpFolder: "C:/pkg", php: new PhpEnvironment(pkg.Folder, php, @"C:\links\php"));
            var apache = File.ReadAllText(pkg.PathFor("components/apache2/conf/httpd.conf"));
            Assert.Contains("/components/složka\"\nInclude", apache);
            Assert.Contains("PHPIniDir \"C:/links/php\"", apache);
            var ini = File.ReadAllText(pkg.PathFor("components/složka/php.ini"));
            Assert.Contains("extension_dir = \"C:/links/php/ext\"\ncurl.cainfo = \"C:/pkg/app/settings/cacert.pem\"\nerror_log = \"C:/pkg/app/logs", ini);
        }

        [Theory]
        [InlineData("5.6", "stary admin")]
        [InlineData("7.1", "stary admin")]
        [InlineData("7.2", "phpmyadmin")]
        [InlineData("8.6", "phpmyadmin")]
        public void PhpMyAdminFollowsThePhpBranch(string branch, string folder)
        {
            using var pkg = new TempPackage();
            Templates(pkg);
            Assert.Equal(folder, Path.GetFileName(PhpMyAdminInstallations.Select(pkg.Folder, branch)));
            Assert.Equal(folder != "phpmyadmin", PhpMyAdminInstallations.NeedsOldSeries(branch));
        }

        [Theory]
        [InlineData(true, "# sql_mode: MariaDB default\n")]
        [InlineData(false, "sql_mode = \"\"\n")]
        public void StrictModeIsWrittenForMariaDb(bool strict, string expected)
        {
            using var pkg = new TempPackage();
            Templates(pkg);
            var settings = new LauncherSettings { StrictSql = strict, PhpBranch = "5.6" };
            Configuration.Save(pkg.Folder, settings);
            Assert.Equal(expected, File.ReadAllText(pkg.PathFor("components/mysql/my.ini")));
            var loaded = LauncherSettings.Load(pkg.Folder);
            Assert.Equal((strict, true, "5.6"), (loaded.StrictSql, loaded.ShowPhpErrors, loaded.PhpBranch));
        }

        [Fact]
        public void PhpChangeStopsApacheAndSwitchesRestartOnlyTheirServer()
        {
            var before = new LauncherSettings { PhpBranch = "8.4" };
            var php = before.Clone();
            php.PhpBranch = "7.4";
            var plan = SettingsRestartPlan.ForSave("/pkg", before, php, true, true);
            Assert.Equal((true, false, false), (plan.StopApache, plan.ReloadApache, plan.RestartMariaDb));
            var sql = before.Clone();
            sql.StrictSql = false;
            plan = SettingsRestartPlan.ForSave("/pkg", before, sql, true, true);
            Assert.Equal((false, false, true), (plan.StopApache, plan.ReloadApache, plan.RestartMariaDb));
            var errors = before.Clone();
            errors.ShowPhpErrors = false;
            plan = SettingsRestartPlan.ForSave("/pkg", before, errors, true, true);
            Assert.Equal((false, true, false), (plan.StopApache, plan.ReloadApache, plan.RestartMariaDb));
        }

        [Theory]
        [InlineData(true, "On")]
        [InlineData(false, "Off")]
        public void PhpErrorsFollowTheSetting(bool show, string expected)
        {
            var settings = new LauncherSettings { ShowPhpErrors = show };
            Assert.Equal("display_errors = " + expected, Configuration.Render("display_errors = {phperrors}", "/pkg", settings, 8080));
        }
    }
}
