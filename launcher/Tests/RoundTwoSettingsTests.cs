using System;
using System.IO;
using System.Text;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class RoundTwoSettingsTests
    {
        [Theory]
        [InlineData("cs-CZ", "cs")]
        [InlineData("cs", "cs")]
        [InlineData("en-US", "en")]
        [InlineData("sk-SK", "en")]
        public void FirstStartPersistsWindowsUiLanguageFallback(string uiCulture, string expected)
        {
            using var pkg = new TempPackage();
            Assert.Equal(expected, LauncherSettings.LoadOrImport(pkg.Folder, uiLanguage: uiCulture).Language);
            Assert.Equal(expected, LauncherSettings.LoadOrImport(pkg.Folder, uiLanguage: "fr-FR").Language);
        }

        [Fact]
        public void AnsiLegacyIniImportsLanguageAndRootWithoutChangingOriginal()
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/usbwebserver.ini", "");
            var path = pkg.PathFor("settings/usbwebserver.ini");
            var bytes = Encoding.Latin1.GetBytes("[algemeen]\nlang=English\nroot={path}/Café\n");
            File.WriteAllBytes(path, bytes);
            Assert.Throws<DecoderFallbackException>(() => LauncherSettings.LoadOrImport(pkg.Folder));
            var settings = LauncherSettings.LoadOrImport(pkg.Folder, Encoding.Latin1, "cs-CZ");
            Assert.Equal("en", settings.Language);
            Assert.Equal("{path}/Café", settings.RootDirectory);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }

        [Fact]
        public void AnsiCurrentIniWarnsWithoutWritingUntilSave()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var path = pkg.PathFor("settings/simplewamp.ini");
            var bytes = Encoding.Latin1.GetBytes("[launcher]\nroot_directory={path}/Café\n");
            File.WriteAllBytes(path, bytes);
            var warnings = new System.Collections.Generic.List<string>();
            var settings = LauncherSettings.LoadOrImport(pkg.Folder, Encoding.Latin1, fallback: warnings.Add);
            Assert.Equal("{path}/Café", settings.RootDirectory);
            Assert.Equal(path, Assert.Single(warnings));
            Assert.Equal(bytes, File.ReadAllBytes(path));

            Configuration.Save(pkg.Folder, settings);
            var saved = File.ReadAllBytes(path);
            Assert.False(saved.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
            Assert.Contains("root_directory={path}/Café", new UTF8Encoding(false, true).GetString(saved));
            Assert.Equal(settings.RootDirectory, LauncherSettings.LoadOrImport(pkg.Folder).RootDirectory);
        }

        [Fact]
        public void FirstStartIniWriteFailureNamesTheIntendedFile()
        {
            using var pkg = new TempPackage();
            var ini = pkg.PathFor("settings/simplewamp.ini");
            Directory.CreateDirectory(ini);
            var failure = Assert.Throws<IOException>(() => LauncherSettings.LoadOrImport(pkg.Folder));
            Assert.StartsWith(ini + ": ", failure.Message);
        }

        [Fact]
        public void ExistingIniWithoutStartFlagsDefaultsToAutoStartAndCloseToTray()
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/simplewamp.ini", "[launcher]\ntheme=dark\n");
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal("dark", settings.Theme);
            Assert.True(settings.AutoStart);
            Assert.True(settings.CloseToTray);
        }

        [Fact]
        public void UnauthorizedAccessIsTreatedAsIoError()
        {
            Assert.True(Configuration.IsIoError(new UnauthorizedAccessException()));
        }

        [Theory]
        [InlineData(" 80", "3307", "PortRange")]
        [InlineData("+80", "3307", "PortRange")]
        [InlineData("8080", " 80", "PortRange")]
        [InlineData("8080", "+80", "PortRange")]
        [InlineData("0", "3307", "PortRange")]
        [InlineData("8080", "65536", "PortRange")]
        [InlineData("8080", "8080", "DistinctPorts")]
        [InlineData("abc", "3307", "PortRange")]
        [InlineData("1", "65535", null)]
        public void ValidatesPortsBeforeSave(string apache, string db, string error)
        {
            Assert.Equal(error, LauncherSettings.ValidatePorts(apache, db, out int a, out int b));
            if (error == null) Assert.Equal((1, 65535), (a, b));
        }

        [Fact]
        public void PackageRootIsRelativeButSiblingWithSamePrefixIsNot()
        {
            using var pkg = new TempPackage();
            Assert.Equal("{path}", Configuration.StoreRoot(pkg.Folder, pkg.Folder));
            Assert.Equal("{path}/www space/č", Configuration.StoreRoot(pkg.Folder, pkg.PathFor("www space/č")));
            Assert.Equal((pkg.Folder + "-other").Replace('\\', '/'), Configuration.StoreRoot(pkg.Folder, pkg.Folder + "-other"));
        }

        [Theory]
        [InlineData(@"C:\pkg\", "{path}", "C:/pkg")]
        [InlineData(@"C:\pkg\", @"D:\www\", "D:/www")]
        [InlineData(@"C:\", "{path}", "C:")]
        [InlineData(@"\\host\share\", "{path}", "//host/share")]
        [InlineData(@"C:\pkg\", "{path}//www//", "C:/pkg/www")]
        [InlineData(@"C:\pkg\", "{path}/literal{path}", "C:/pkg/literal{path}")]
        public void RootTemplateHasNoDuplicatePathSeparator(string folder, string root, string prefix)
        {
            Assert.Equal(prefix + "/cgi-bin/", Configuration.Render("{rootdir}/cgi-bin/", folder,
                new LauncherSettings { RootDirectory = root }, 8080));
        }

        [Theory]
        [InlineData(@"C:\", "C:/")]
        [InlineData("/", "/")]
        public void RootAtFilesystemRootStaysAbsoluteWhenUsedWithoutSuffix(string folder, string expected)
        {
            var settings = new LauncherSettings { RootDirectory = "{path}" };
            Assert.Equal(expected + "|" + expected + "cgi-bin",
                Configuration.Render("{rootdir}|{rootdir}/cgi-bin", folder, settings, 8080));
        }

        [Fact]
        public void AnsiTemplateFallbackNamesFileAndWritesUtf8()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            File.WriteAllBytes(pkg.PathFor("settings/httpd.conf"), Encoding.Latin1.GetBytes("Café {port}"));
            Assert.Throws<InvalidDataException>(() => Configuration.Generate(pkg.Folder, new LauncherSettings()));
            string warning = null;
            Configuration.Generate(pkg.Folder, new LauncherSettings(), Encoding.Latin1, name => warning = name);
            Assert.Equal(pkg.PathFor("settings/httpd.conf"), warning);
            Assert.Equal(Encoding.UTF8.GetBytes("Café 8080"), File.ReadAllBytes(pkg.PathFor("apache2/conf/httpd.conf")));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void SavePersistsSettingsAndRegeneratesConfigsWithoutReimporting(bool autoStart, bool closeToTray)
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            LauncherSettings.LoadOrImport(pkg.Folder);
            var settings = new LauncherSettings { ApachePort = 8022, MariaDbPort = 3322, Language = "cs",
                Theme = "dark", RootDirectory = "{path}/public", AutoStart = autoStart, OpenBrowser = true,
                StartMinimized = true, CloseToTray = closeToTray };
            Configuration.Save(pkg.Folder, settings);
            var saved = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal((8022, 3322, "cs", "dark", "{path}/public"),
                (saved.ApachePort, saved.MariaDbPort, saved.Language, saved.Theme, saved.RootDirectory));
            Assert.Equal((autoStart, true, true, closeToTray), (saved.AutoStart, saved.OpenBrowser, saved.StartMinimized, saved.CloseToTray));
            Assert.Equal("8022|3322", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
            Assert.Equal("3322|3322", File.ReadAllText(pkg.PathFor("mysql/my.ini")));
        }

        [Fact]
        public void SavingAnUnchangedDefaultRootKeepsTheIniPortable()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            Directory.CreateDirectory(pkg.PathFor("root"));
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal("{path}/root", settings.RootDirectory);
            Assert.True(Configuration.TryStoreExistingRoot(pkg.Folder, settings.RootDirectory, out var stored));
            settings.RootDirectory = stored;
            settings.ApachePort = 8022;
            Configuration.Save(pkg.Folder, settings);

            Assert.Equal("{path}/root", Ini.Read(pkg.PathFor("settings/simplewamp.ini")).Get("launcher", "root_directory"));
            Assert.Equal(8022, LauncherSettings.LoadOrImport(pkg.Folder).ApachePort);
            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "{path}/missing", out _));
        }

        [Fact]
        public void SaveDoesNotOverwriteIniOrConfigsWhenOutputCannotBeWritten()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);
            var php = pkg.PathFor("php/php.ini");
            File.Delete(php);
            Directory.CreateDirectory(php);
            settings.ApachePort = 8022;
            var error = Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings));
            Assert.Contains(php, error.ToString());
            Assert.Equal(8080, LauncherSettings.LoadOrImport(pkg.Folder).ApachePort);
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
        }

        [Theory]
        [InlineData(true, true, false, false, false, false, false, false)]
        [InlineData(true, true, true, false, false, true, false, false)]
        [InlineData(true, true, false, true, false, false, true, false)]
        [InlineData(true, true, false, false, true, false, true, true)]
        [InlineData(true, true, true, true, true, true, false, true)]
        [InlineData(false, false, true, true, true, false, false, false)]
        [InlineData(false, true, false, false, true, false, false, true)]
        [InlineData(true, false, false, false, true, false, true, false)]
        public void RestartPlanOnlyTouchesActiveServersWithRelevantChanges(bool apache, bool db, bool apachePortChanged,
            bool rootChanged, bool dbPortChanged, bool stopApache, bool reloadApache, bool restartDb)
        {
            var previous = new LauncherSettings();
            var choice = new LauncherSettings
            {
                ApachePort = apachePortChanged ? 8888 : previous.ApachePort,
                MariaDbPort = dbPortChanged ? 3388 : previous.MariaDbPort,
                RootDirectory = rootChanged ? "{path}/site" : "C:/SimpleWAMP/root/",
                Language = "cs", Theme = "dark", OpenBrowser = true, StartMinimized = true,
                CloseToTray = false, AutoStart = false
            };
            var plan = SettingsRestartPlan.ForSave(@"C:\SimpleWAMP", previous, choice, apache, db);
            Assert.Equal((stopApache, reloadApache, restartDb), (plan.StopApache, plan.ReloadApache, plan.RestartMariaDb));
        }

        [Fact]
        public void RootChangeRestartsApacheEvenWhenItCannotReload()
        {
            var plan = SettingsRestartPlan.ForSave(@"C:\SimpleWAMP", new LauncherSettings(),
                new LauncherSettings { RootDirectory = "{path}/site" }, true, true, apacheCanReload: false);
            Assert.True(plan.StopApache);
            Assert.False(plan.ReloadApache);
            Assert.False(plan.RestartMariaDb);
        }

        private static void MakeTemplates(TempPackage pkg)
        {
            foreach (var name in new[] { "httpd.conf", "php.ini", "my.ini" })
                pkg.Write("settings/" + name, "{port}|{mysqlport}");
        }
    }
}
