using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class SettingsTests
    {
        [Fact]
        public void FirstStartWithoutIniPersistsCodeDefaults()
        {
            using var pkg = new TempPackage();
            var path = pkg.PathFor("app/settings/simplewamp.ini");
            var defaults = LauncherSettings.Load(pkg.Folder);
            Assert.Equal(8080, defaults.ApachePort);
            Assert.Equal(3307, defaults.MariaDbPort);
            Assert.Equal("{path}/root", defaults.RootDirectory);
            Assert.Equal("en", defaults.Language);
            Assert.True(defaults.AutoStart);
            Assert.False(defaults.OpenBrowser);
            Assert.False(defaults.StartMinimized);
            Assert.False(defaults.MinimizeToTray);
            Assert.True(defaults.CloseToTray);
            Assert.Equal("system", defaults.Theme);
            var persisted = File.ReadAllText(path).Replace("\r\n", "\n");
            Assert.Equal("[servers]\napache_port=8080\nmariadb_port=3307\nphp=\nphp_errors=1\nstrict_sql=1\n\n[launcher]\n" +
                "root_directory={path}/root\nlanguage=en\nauto_start=1\nopen_browser=0\n" +
                "start_minimized=0\nminimize_to_tray=0\nclose_to_tray=1\ntheme=system\n", persisted);
            Assert.Equal(8080, LauncherSettings.Load(pkg.Folder).ApachePort);
            Assert.Equal(persisted, File.ReadAllText(path).Replace("\r\n", "\n"));
        }

        [Fact]
        public void ExistingIniReadIgnoresUnknownKeysAndUsesDefaultsForInvalidOrMissingKeys()
        {
            using var pkg = new TempPackage();
            const string existing = "[SERVERS]\napache_port=65536\nweb_port=8010\n[misc]\nmariadb_port=3310\n[launcher]\nauto_start=off\nopen_browser=maybe\nroot_directory={path}/A;B=C\n";
            pkg.Write("app/settings/simplewamp.ini", existing);
            var result = LauncherSettings.Load(pkg.Folder);
            Assert.Equal(8080, result.ApachePort);
            Assert.Equal(3307, result.MariaDbPort);
            Assert.Equal("{path}/A;B=C", result.RootDirectory);
            Assert.False(result.AutoStart);
            Assert.False(result.OpenBrowser);
            Assert.Equal(existing, File.ReadAllText(pkg.PathFor("app/settings/simplewamp.ini")));
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("minimize_to_tray=not-a-flag", false)]
        [InlineData("minimize_to_tray=0", false)]
        [InlineData("minimize_to_tray=1", true)]
        public void MinimizeDecisionIgnoresOtherTraySettingsAndSurvivesClone(string line, bool expected)
        {
            using var pkg = new TempPackage();
            pkg.Write("app/settings/simplewamp.ini", "[launcher]\nstart_minimized=1\nclose_to_tray=1\n" + line + "\n");
            var settings = LauncherSettings.Load(pkg.Folder);
            Assert.Equal(expected, settings.MinimizeToTray);
            Assert.Equal(expected, LauncherSettings.ShouldHideOnMinimize(settings.Clone()));
            settings.StartMinimized = settings.CloseToTray = false;
            Assert.Equal(expected, LauncherSettings.ShouldHideOnMinimize(settings));
        }

        [Theory]
        [InlineData("\n", false)]
        [InlineData("\n", true)]
        [InlineData("\r\n", false)]
        [InlineData("\r\n", true)]
        public void MinimizeToTrayRoundTripsViaAtomicSaveWithExistingIniFormat(string newline, bool bom)
        {
            using var pkg = new TempPackage();
            pkg.Write("app/settings/httpd.conf", "# Apache");
            pkg.Write("app/settings/my.ini", "# MariaDB");
            pkg.Write("app/settings/php.ini", "# PHP");
            Directory.CreateDirectory(pkg.PathFor("components/apache2/conf"));
            Directory.CreateDirectory(pkg.PathFor("components/mysql"));
            Directory.CreateDirectory(pkg.PathFor("components/php"));
            var path = pkg.PathFor("app/settings/simplewamp.ini");
            var encoding = new System.Text.UTF8Encoding(bom);
            File.WriteAllText(path, "[launcher]" + newline + "language=en" + newline, encoding);
            var settings = LauncherSettings.Load(pkg.Folder);
            foreach (bool value in new[] { true, false })
            {
                settings.MinimizeToTray = value;
                Configuration.Save(pkg.Folder, settings);
                Assert.Equal(value, LauncherSettings.Load(pkg.Folder).MinimizeToTray);
                var raw = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path));
                Assert.Equal(bom, raw.StartsWith("\uFEFF", System.StringComparison.Ordinal));
                Assert.Contains("minimize_to_tray=" + (value ? "1" : "0") + newline, raw);
                Assert.DoesNotContain("\n", raw.Replace(newline, ""));
            }
        }

        [Fact]
        public void IniSupportsCommentsSectionsAndCaseInsensitiveKeys()
        {
            var ini = Ini.Parse("\uFEFF; comment\n[ Servers ]\nApAcHe = 8010\n# comment\napache= 8011\n[launcher]\nroot = \"D:/A=B;C\"\nmalformed\n");
            Assert.Equal("8011", ini.Get("servers", "APACHE"));
            Assert.Equal("D:/A=B;C", ini.Get("Launcher", "root"));
            Assert.Null(ini.Get("unknown", "apache"));
        }
    }
}
