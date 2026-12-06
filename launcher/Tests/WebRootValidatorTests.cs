using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class WebRootValidatorTests
    {
        private const string WinPkg = @"C:\Users\Dev\SimpleWAMP";

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\t\r\n")]
        public void EmptyOrWhitespaceRootIsInvalid(string input)
        {
            var result = WebRootValidator.Validate(WinPkg, input);
            Assert.False(result.IsValid);
            Assert.Equal(WebRootValidationError.Empty, result.Error);
        }

        [Theory]
        [InlineData("{path}")]
        [InlineData("{path}/")]
        [InlineData("{path}\\")]
        [InlineData(".")]
        [InlineData("./")]
        [InlineData("{path}/root/..")]
        [InlineData("root/../")]
        [InlineData(@"C:\Users\Dev\SimpleWAMP")]
        [InlineData(@"c:\users\dev\simplewamp\")]
        [InlineData("C:/Users/Dev/SimpleWAMP///")]
        public void PackageFolderItselfIsInvalid(string input)
        {
            var result = WebRootValidator.Validate(WinPkg, input);
            Assert.False(result.IsValid);
            Assert.Equal(WebRootValidationError.EqualsPackage, result.Error);
        }

        [Theory]
        [InlineData("..")]
        [InlineData("../")]
        [InlineData("{path}/..")]
        [InlineData("{path}/root/../..")]
        [InlineData(@"C:\Users\Dev")]
        [InlineData(@"c:\users\dev\")]
        [InlineData(@"C:\Users")]
        [InlineData(@"C:\")]
        [InlineData("C:/")]
        [InlineData("C:")]
        public void AncestorOfPackageFolderIsInvalid(string input)
        {
            var result = WebRootValidator.Validate(WinPkg, input);
            Assert.False(result.IsValid);
            Assert.Equal(WebRootValidationError.AncestorOfPackage, result.Error);
        }

        [Theory]
        [InlineData("", "root")]
        [InlineData("{path}/settings", "root")]
        [InlineData("{path}/custom", "custom")]
        [InlineData("{path}/custom/missing/child", "custom")]
        [InlineData("{path}/root", "root")]
        public void BrowseStartsAtExistingRootOrClosestParent(string input, string expected)
        {
            var package = Path.Combine(Path.GetTempPath(), "SimpleWamp");
            string root = Path.Combine(package, "root"), custom = Path.Combine(package, "custom");
            Assert.Equal(Path.Combine(package, expected), WebRootValidator.InitialBrowseFolder(package, input,
                candidate => candidate == package || candidate == root || candidate == custom));
        }

        [Fact]
        public void MissingDefaultRootFallsBackToPackageNotShellTree()
        {
            var package = Path.Combine(Path.GetTempPath(), "SimpleWamp");
            Assert.Equal(package, WebRootValidator.InitialBrowseFolder(package, null, candidate => candidate == package));
        }

        [Fact]
        public void PosixRootAncestorIsInvalid()
        {
            var result = WebRootValidator.Validate("/opt/apps/SimpleWAMP", "/");
            Assert.False(result.IsValid);
            Assert.Equal(WebRootValidationError.AncestorOfPackage, result.Error);
        }

        [Theory]
        [InlineData("{path}/settings", "settings")]
        [InlineData("{path}/SETTINGS/", "settings")]
        [InlineData("{path}/mysql", "mysql")]
        [InlineData("{path}/MySQL/data", "mysql")]
        [InlineData("{path}/apache2", "apache2")]
        [InlineData("{path}/APACHE2/conf/", "apache2")]
        [InlineData("{path}/php", "php")]
        [InlineData("{path}/root/../PHP/ext", "php")]
        [InlineData("{path}/phpmyadmin", "phpmyadmin")]
        [InlineData("{path}/phpMyAdmin/tmp", "phpmyadmin")]
        [InlineData("{path}/logs", "logs")]
        [InlineData("{path}/LOGS/error.log", "logs")]
        [InlineData("{path}/tmp", "tmp")]
        [InlineData("tmp/sub", "tmp")]
        [InlineData(@"c:\users\dev\simplewamp\MYSQL\data\", "mysql")]
        public void ReservedPackageSubfoldersAreInvalid(string input, string expectedReserved)
        {
            var result = WebRootValidator.Validate(WinPkg, input);
            Assert.False(result.IsValid);
            Assert.Equal(WebRootValidationError.ReservedPackageFolder, result.Error);
            Assert.Equal(expectedReserved, result.ReservedFolder);
        }

        [Theory]
        [InlineData("{path}/root")]
        [InlineData("{path}/root/")]
        [InlineData("{path}/www")]
        [InlineData("{path}/root/../www")]
        [InlineData("{path}/mysql-backup")]
        [InlineData("{path}/settings_site")]
        [InlineData("www")]
        [InlineData(@"C:\Users\Dev\SimpleWAMP-other")]
        [InlineData(@"C:\Users\Dev\OtherSite")]
        [InlineData(@"D:\sites\mysql")]
        [InlineData(@"D:\web\public\")]
        public void ValidSubfoldersAndExternalFoldersAreAccepted(string input)
        {
            var result = WebRootValidator.Validate(WinPkg, input);
            Assert.True(result.IsValid, $"Expected '{input}' to be valid, got {result.Error}");
        }

        [Fact]
        public void TryStoreExistingRootRejectsInvalidAndMissingPathsAndAcceptsValidOnes()
        {
            using var pkg = new TempPackage();
            Directory.CreateDirectory(pkg.PathFor("root"));
            Directory.CreateDirectory(pkg.PathFor("www"));
            Directory.CreateDirectory(pkg.PathFor("mysql/data"));
            Directory.CreateDirectory(pkg.PathFor("settings"));

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "", out _, out var emptyErr));
            Assert.Equal(WebRootValidationError.Empty, emptyErr.Error);

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "   ", out _, out _));
            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, ".", out _, out var pkgErr));
            Assert.Equal(WebRootValidationError.EqualsPackage, pkgErr.Error);

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "..", out _, out var ancErr));
            Assert.Equal(WebRootValidationError.AncestorOfPackage, ancErr.Error);

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "{path}/mysql/data", out _, out var resErr));
            Assert.Equal(WebRootValidationError.ReservedPackageFolder, resErr.Error);
            Assert.Equal("mysql", resErr.ReservedFolder);

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "{path}/does-not-exist", out _, out var missErr));
            Assert.Equal(WebRootValidationError.NotFound, missErr.Error);

            Assert.True(Configuration.TryStoreExistingRoot(pkg.Folder, "{path}/www/", out string storedWww, out var okWww));
            Assert.True(okWww.IsValid);
            Assert.Equal("{path}/www", storedWww);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("cs")]
        public void LocalizedErrorMessagesAreSingleLineAndNonEmpty(string lang)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, lang);
            foreach (var input in new[] { "", "{path}", "..", "{path}/mysql" })
            {
                var res = WebRootValidator.Validate(WinPkg, input);
                var msg = WebRootValidator.FormatError(res, text);
                Assert.False(string.IsNullOrWhiteSpace(msg));
                Assert.DoesNotContain("\n", msg);
                Assert.DoesNotContain("\r", msg);
            }
            var missing = new WebRootValidationResult(WebRootValidationError.NotFound, "D:/nope");
            Assert.False(string.IsNullOrWhiteSpace(WebRootValidator.FormatError(missing, text)));
            var startupMsg = text.Get("InvalidRootStartupFallback");
            Assert.Equal(lang == "cs" ? "Neplatný kořen webu. Používá se {path}/root."
                : "Invalid web root. Using {path}/root.", startupMsg);
        }

        [Theory]
        [InlineData("{path}/mysql.", "mysql")]
        [InlineData("{path}/mysql /data", "mysql")]
        [InlineData("{path}/mysql. ./data", "mysql")]
        [InlineData("{path}/mysql::$INDEX_ALLOCATION", "mysql")]
        [InlineData("{path}/MYSQL~1", "mysql")]
        [InlineData("{path}/PHPMYA~1/data", "phpmyadmin")]
        [InlineData("{path}/SETTI~12", "settings")]
        [InlineData(@"\\?\C:\Pack\SimpleWAMP\mysql", "mysql")]
        [InlineData(@"\\.\C:\Pack\SimpleWAMP\SETTINGS.\data", "settings")]
        public void WindowsAliasesOfReservedFoldersAreRejected(string input, string reserved)
        {
            var result = WebRootValidator.Validate("C:/Pack/SimpleWAMP", input);
            Assert.Equal(WebRootValidationError.ReservedPackageFolder, result.Error);
            Assert.Equal(reserved, result.ReservedFolder);
        }

        [Theory]
        [InlineData("C:/Pack/SimpleWAMP", @"\\?\C:\Pack\SimpleWAMP.", WebRootValidationError.EqualsPackage)]
        [InlineData("C:/Pack/SimpleWAMP", @"\\.\C:\Pack", WebRootValidationError.AncestorOfPackage)]
        [InlineData("//server/share/SimpleWAMP", @"\\?\UNC\server\share\SimpleWAMP\mysql", WebRootValidationError.ReservedPackageFolder)]
        [InlineData(@"\\?\C:\Pack\SimpleWAMP", "C:/Pack/SimpleWAMP/mysql", WebRootValidationError.ReservedPackageFolder)]
        public void WindowsPrefixedPathsAreComparedAgainstTheSamePackage(string package, string input, WebRootValidationError error)
        {
            Assert.Equal(error, WebRootValidator.Validate(package, input).Error);
        }

        [Theory]
        [InlineData("{path}/root/MYSQL~1")]
        [InlineData("{path}/MYSQL~X")]
        [InlineData("{path}/PHPMYA~123")]
        [InlineData(@"\\?\C:\Other\MYSQL~1")]
        public void UnrelatedPathsAreNotRejectedAsReservedAliases(string input)
        {
            Assert.True(WebRootValidator.Validate("C:/Pack/SimpleWAMP", input).IsValid);
        }

        [Theory]
        [InlineData("")]
        [InlineData("{path}")]
        [InlineData("..")]
        [InlineData("{path}/settings")]
        [InlineData("{path}/mysql/data")]
        public void StartupSanitizeFallsBackToDefaultRootWhenIniContainsInvalidRoot(string badRoot)
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/simplewamp.ini", "[launcher]\nroot_directory=" + badRoot + "\n");
            var loaded = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal(badRoot, loaded.RootDirectory);

            bool valid = WebRootValidator.SanitizeForStartup(pkg.Folder, loaded, out string original, out var failure);
            Assert.False(valid);
            Assert.Equal(badRoot, original);
            Assert.False(failure.IsValid);
            Assert.Equal("{path}/root", loaded.RootDirectory);
        }

        [Fact]
        public async Task SettingsApplierRejectsInvalidRootWithoutTouchingServers()
        {
            var rt = new NoOpRuntime();
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.RootDirectory = "{path}/mysql";

            var ex = await Assert.ThrowsAsync<WebRootValidationException>(() =>
                SettingsApplier.ApplyAsync(WinPkg, prev, next, rt, CancellationToken.None));
            Assert.Equal(WebRootValidationError.ReservedPackageFolder, ex.Result.Error);
            Assert.False(rt.Touched);
        }

        private sealed class NoOpRuntime : ISettingsRuntime
        {
            public bool Touched { get; private set; }
            public bool ApacheHasProcesses => true;
            public bool MariaDbHasProcesses => true;
            public bool ApacheCanReload => true;
            public Task StopApacheAsync(CancellationToken cancel) { Touched = true; return Task.CompletedTask; }
            public Task StartApacheAsync(CancellationToken cancel) { Touched = true; return Task.CompletedTask; }
            public Task ReloadApacheAsync(CancellationToken cancel) { Touched = true; return Task.CompletedTask; }
            public Task StopMariaDbAsync(CancellationToken cancel) { Touched = true; return Task.CompletedTask; }
            public Task StartMariaDbAsync(CancellationToken cancel) { Touched = true; return Task.CompletedTask; }
            public void SaveConfiguration(LauncherSettings choice, Action<string> ansiFallback) { Touched = true; }
            public void CommitLiveSettings(LauncherSettings choice, bool languageChanged) { Touched = true; }
            public void OnRestarting(SettingsRestartNotice notice) { Touched = true; }
        }
    }
}
