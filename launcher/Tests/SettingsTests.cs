using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class SettingsTests
    {
        [Fact]
        public void FirstStartWithoutEitherIniPersistsCodeDefaults()
        {
            using var pkg = new TempPackage();
            var path = pkg.PathFor("settings/simplewamp.ini");
            var defaults = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal(8080, defaults.ApachePort);
            Assert.Equal(3307, defaults.MariaDbPort);
            Assert.Equal("{path}/root", defaults.RootDirectory);
            Assert.Equal("en", defaults.Language);
            Assert.True(defaults.AutoStart);
            Assert.False(defaults.OpenBrowser);
            Assert.False(defaults.StartMinimized);
            Assert.True(defaults.CloseToTray);
            Assert.Equal("system", defaults.Theme);
            var persisted = File.ReadAllText(path).Replace("\r\n", "\n");
            Assert.Equal("[servers]\napache_port=8080\nmariadb_port=3307\n\n[launcher]\n" +
                "root_directory={path}/root\nlanguage=en\nauto_start=1\nopen_browser=0\n" +
                "start_minimized=0\nclose_to_tray=1\ntheme=system\n", persisted);
            pkg.Write("settings/usbwebserver.ini", "[apache]\nport=8181\n");
            Assert.Equal(8080, LauncherSettings.LoadOrImport(pkg.Folder).ApachePort);
            Assert.Equal(persisted, File.ReadAllText(path).Replace("\r\n", "\n"));
        }

        [Fact]
        public void LegacySettingsAreImportedOnceWithoutChangingOriginal()
        {
            using var pkg = new TempPackage();
            const string original = "[Apache]\nport=8181\n[MySQL]\nport=3311\n[algemeen]\nroot={path}/Site One\nlang=Czech\nslocal=1\nlocal=0\nhide=1\n";
            pkg.Write("settings/usbwebserver.ini", original);
            var imported = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal(8181, imported.ApachePort);
            Assert.Equal(3311, imported.MariaDbPort);
            Assert.Equal("{path}/Site One", imported.RootDirectory);
            Assert.Equal("cs", imported.Language);
            Assert.True(imported.OpenBrowser);
            Assert.True(imported.StartMinimized);
            Assert.True(imported.AutoStart);
            Assert.True(File.Exists(pkg.PathFor("settings/simplewamp.ini")));
            Assert.Equal(original, File.ReadAllText(pkg.PathFor("settings/usbwebserver.ini")));

            pkg.Write("settings/usbwebserver.ini", "[Apache]\nport=9000\n");
            var reloaded = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal(8181, reloaded.ApachePort);
            Assert.Equal(3311, reloaded.MariaDbPort);
            Assert.Equal("{path}/Site One", reloaded.RootDirectory);
            Assert.Equal("cs", reloaded.Language);
            Assert.True(reloaded.OpenBrowser);
            Assert.True(reloaded.StartMinimized);
        }

        [Fact]
        public void ExistingIniWinsEvenWhenKeysAreInvalidOrMissing()
        {
            using var pkg = new TempPackage();
            const string existing = "[SERVERS]\napache_port=65536\n[misc]\nignored\n[launcher]\nauto_start=off\nopen_browser=maybe\nroot_directory={path}/A;B=C\n";
            pkg.Write("settings/simplewamp.ini", existing);
            pkg.Write("settings/usbwebserver.ini", "[apache]\nport=8010\n[mysql]\nport=3310\n");
            var result = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal(8080, result.ApachePort);
            Assert.Equal(3307, result.MariaDbPort);
            Assert.Equal("{path}/A;B=C", result.RootDirectory);
            Assert.False(result.AutoStart);
            Assert.False(result.OpenBrowser);
            Assert.Equal(existing, File.ReadAllText(pkg.PathFor("settings/simplewamp.ini")));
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
