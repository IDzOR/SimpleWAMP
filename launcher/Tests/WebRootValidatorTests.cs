using System;
using System.Collections.Generic;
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
        [InlineData("{path}/app/settings", "root")]
        [InlineData("{path}/custom", "custom")]
        [InlineData("{path}/custom/missing/child", "root")]
        [InlineData("{path}/custom/missing", "root")]
        [InlineData("{path}/components/mysql", "root")]
        [InlineData("{path}/root", "root")]
        public void BrowseStartsAtExistingWebRootOrPackagedRoot(string input, string expected)
        {
            var package = Path.Combine(Path.GetTempPath(), "SimpleWamp");
            string root = Path.Combine(package, "root"), custom = Path.Combine(package, "custom");
            Assert.Equal(Path.Combine(package, expected), WebRootValidator.InitialBrowseFolder(package, input,
                candidate => candidate == package || candidate == root || candidate == custom, _ => { }, null));
        }

        [Theory]
        [InlineData("app/settings")]
        [InlineData("components")]
        [InlineData("data/mysql")]
        [InlineData("components/apache2")]
        [InlineData("components/php")]
        [InlineData("components/phpmyadmin")]
        [InlineData("app/logs")]
        [InlineData("app/docs")]
        [InlineData("app/tmp")]
        public void ExistingReservedFolderIsNotUsedAsInitialBrowseFolder(string relativePath)
        {
            var package = Path.Combine(Path.GetTempPath(), "web-root-" + Guid.NewGuid().ToString("N"));
            try
            {
                var root = Directory.CreateDirectory(Path.Combine(package, "root"));
                Directory.CreateDirectory(Path.Combine(package, relativePath));
                Assert.Equal(root.FullName, WebRootValidator.InitialBrowseFolder(package, "{path}/" + relativePath, Directory.Exists, _ => { }, null));
                root.Delete();
                Assert.Null(WebRootValidator.InitialBrowseFolder(package, "{path}/" + relativePath, Directory.Exists, _ => { }, null));
            }
            finally { Directory.Delete(package, recursive: true); }
        }

        [Fact]
        public void MissingDefaultRootNeverFallsBackToPackage()
        {
            var package = Path.Combine(Path.GetTempPath(), "SimpleWamp");
            Assert.Null(WebRootValidator.InitialBrowseFolder(package, null, candidate => candidate == package, _ => { }, null));
        }

        [Theory]
        [InlineData("saved", "custom")]
        [InlineData("root exists", "root")]
        [InlineData("create root", "root")]
        [InlineData("create documents root", "documents root")]
        [InlineData("documents only", "documents")]
        [InlineData("nothing", null)]
        public void StartupRevertAndPickerChooseTheSameExistingRoot(string situation, string expected)
        {
            string package = Path.Combine(Path.GetTempPath(), "WebRootPolicyPackage");
            string custom = Path.Combine(package, "custom");
            string root = Path.Combine(package, "root");
            string docs = Path.Combine(Path.GetTempPath(), "WebRootPolicyDocuments");
            string userRoot = Path.Combine(docs, "SimpleWAMP", "root");
            string absolute = expected == "custom" ? custom : expected == "root" ? root
                : expected == "documents root" ? userRoot : expected == "documents" ? docs : null;
            const string Saved = "{path}/custom";
            var attempts = new List<string>();
            var initial = new HashSet<string>();
            if (situation == "saved") initial.Add(custom);
            if (situation == "root exists") initial.Add(root);
            if (situation == "documents only") initial.Add(docs);
            var directories = new HashSet<string>(initial);
            void TryCreate(string path)
            {
                attempts.Add(path);
                if ((situation == "create root" && path == root) || (situation == "create documents root" && path == userRoot))
                    directories.Add(path);
            }
            var expectedAttempts = situation == "saved" || situation == "root exists" ? Array.Empty<string>()
                : situation == "create root" ? new[] { root } : new[] { root, userRoot };

            Assert.Equal(absolute, WebRootValidator.ResolveSafeRevertRoot(package, Saved, directories.Contains, TryCreate, docs, out _));
            Assert.Equal(expectedAttempts, attempts);
            if (absolute != null) Assert.Contains(absolute, directories);
            directories = new HashSet<string>(initial);
            Assert.Equal(absolute, WebRootValidator.InitialBrowseFolder(package, Saved, directories.Contains, TryCreate, docs));
            directories = new HashSet<string>(initial);
            var settings = new LauncherSettings { RootDirectory = Saved };
            Assert.Equal(situation == "saved", WebRootValidator.SanitizeForStartup(package, settings, out _, out _, directories.Contains, TryCreate, docs));
            Assert.Equal(absolute == null ? null : Configuration.StoreRoot(package, absolute), settings.RootDirectory);
        }

        [Fact]
        public void RenamedRootRecoversToNewPackagedFolderAndPersistsThroughNormalSave()
        {
            using var pkg = new TempPackage();
            string previous = pkg.PathFor("test-web");
            Directory.CreateDirectory(previous);
            Directory.Move(previous, pkg.PathFor("test-web-docasne"));
            pkg.Write("app/settings/httpd.conf", "DocumentRoot \"{rootdir}\"\n");
            pkg.Write("app/settings/my.ini", "[mysqld]\n");
            pkg.Write("app/settings/php.ini", "[PHP]\n");
            pkg.Write("app/settings/simplewamp.ini", "[launcher]\nroot_directory={path}/test-web\n");
            Directory.CreateDirectory(pkg.PathFor("components/apache2/conf"));
            Directory.CreateDirectory(pkg.PathFor("components/mysql"));
            Directory.CreateDirectory(pkg.PathFor("components/php"));

            var settings = LauncherSettings.Load(pkg.Folder);
            string safe = WebRootValidator.InitialBrowseFolder(pkg.Folder, settings.RootDirectory);
            Assert.Equal(pkg.PathFor("root"), safe);
            Assert.True(Directory.Exists(safe));
            Assert.False(WebRootValidator.SanitizeForStartup(pkg.Folder, settings, out _, out var failure));
            Assert.Equal(WebRootValidationError.NotFound, failure.Error);
            Configuration.Save(pkg.Folder, settings);
            Assert.Equal("{path}/root", LauncherSettings.Load(pkg.Folder).RootDirectory);
            Assert.Contains(Configuration.ResolveRoot(pkg.Folder, "{path}/root"), File.ReadAllText(pkg.PathFor("components/apache2/conf/httpd.conf")));
        }

        [Theory]
        [InlineData("{path}", "app/settings")]
        [InlineData("..", "components")]
        [InlineData("{path}/app/settings", "..")]
        public void UnsafePackagePathsAreNeverReturnedEvenIfTheyExist(string saved, string docsInput)
        {
            var package = Path.Combine(Path.GetTempPath(), "WebRootPolicyPackage");
            var docs = Path.GetFullPath(Path.Combine(package, docsInput));
            var root = Path.Combine(package, "root");
            Assert.Null(WebRootValidator.ResolveSafeRevertRoot(package, saved, path => path != root && path != Path.Combine(docs, "SimpleWAMP", "root"),
                _ => { }, docs, out var failure));
            Assert.False(failure.IsValid);
        }

        [Fact]
        public void PosixRootAncestorIsInvalid()
        {
            var result = WebRootValidator.Validate("/opt/apps/SimpleWAMP", "/");
            Assert.False(result.IsValid);
            Assert.Equal(WebRootValidationError.AncestorOfPackage, result.Error);
        }

        [Theory]
        [InlineData("{path}/app/settings", "app")]
        [InlineData("{path}/APP/settings/", "app")]
        [InlineData("{path}/components/mysql", "components")]
        [InlineData("{path}/components/MySQL/data", "components")]
        [InlineData("{path}/components/apache2", "components")]
        [InlineData("{path}/components/APACHE2/conf/", "components")]
        [InlineData("{path}/components/php", "components")]
        [InlineData("{path}/root/../components/PHP/ext", "components")]
        [InlineData("{path}/components/phpmyadmin", "components")]
        [InlineData("{path}/components/phpMyAdmin/tmp", "components")]
        [InlineData("{path}/app/logs", "app")]
        [InlineData("{path}/APP/LOGS/error.log", "app")]
        [InlineData("{path}/app/tmp", "app")]
        [InlineData("app/tmp/sub", "app")]
        [InlineData(@"c:\users\dev\simplewamp\components\MYSQL\data\", "components")]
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
            Directory.CreateDirectory(pkg.PathFor("data/mysql"));
            Directory.CreateDirectory(pkg.PathFor("app/settings"));

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "", out _, out var emptyErr));
            Assert.Equal(WebRootValidationError.Empty, emptyErr.Error);

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "   ", out _, out _));
            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, ".", out _, out var pkgErr));
            Assert.Equal(WebRootValidationError.EqualsPackage, pkgErr.Error);

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "..", out _, out var ancErr));
            Assert.Equal(WebRootValidationError.AncestorOfPackage, ancErr.Error);

            Assert.False(Configuration.TryStoreExistingRoot(pkg.Folder, "{path}/data/mysql", out _, out var resErr));
            Assert.Equal(WebRootValidationError.ReservedPackageFolder, resErr.Error);
            Assert.Equal("data", resErr.ReservedFolder);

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
            foreach (var input in new[] { "", "{path}", "..", "{path}/components/mysql" })
            {
                var res = WebRootValidator.Validate(WinPkg, input);
                var msg = WebRootValidator.FormatError(res, text);
                Assert.False(string.IsNullOrWhiteSpace(msg));
                Assert.DoesNotContain("\n", msg);
                Assert.DoesNotContain("\r", msg);
            }
            var missing = new WebRootValidationResult(WebRootValidationError.NotFound, "D:/nope");
            Assert.False(string.IsNullOrWhiteSpace(WebRootValidator.FormatError(missing, text)));
            var startupMsg = text.Format("InvalidRootStartupFallback", "{path}/root");
            Assert.Equal(lang == "cs" ? "Neplatný kořen webu. Používá se {path}/root."
                : "Invalid web root. Using {path}/root.", startupMsg);
        }

        [Theory]
        [InlineData("{path}/components.", "components")]
        [InlineData("{path}/components /mysql/data", "components")]
        [InlineData("{path}/components. ./mysql/data", "components")]
        [InlineData("{path}/components::$INDEX_ALLOCATION", "components")]
        [InlineData("{path}/COMPON~1", "components")]
        [InlineData("{path}/COMPON~2/data", "components")]
        [InlineData("{path}/DATA./mysql", "data")]
        [InlineData(@"\\?\C:\Pack\SimpleWAMP\components\mysql", "components")]
        [InlineData(@"\\.\C:\Pack\SimpleWAMP\APP.\settings", "app")]
        public void WindowsAliasesOfReservedFoldersAreRejected(string input, string reserved)
        {
            var result = WebRootValidator.Validate("C:/Pack/SimpleWAMP", input);
            Assert.Equal(WebRootValidationError.ReservedPackageFolder, result.Error);
            Assert.Equal(reserved, result.ReservedFolder);
        }

        [Theory]
        [InlineData("C:/Pack/SimpleWAMP", @"\\?\C:\Pack\SimpleWAMP.", WebRootValidationError.EqualsPackage)]
        [InlineData("C:/Pack/SimpleWAMP", @"\\.\C:\Pack", WebRootValidationError.AncestorOfPackage)]
        [InlineData("//server/share/SimpleWAMP", @"\\?\UNC\server\share\SimpleWAMP\components\mysql", WebRootValidationError.ReservedPackageFolder)]
        [InlineData(@"\\?\C:\Pack\SimpleWAMP", "C:/Pack/SimpleWAMP/components/mysql", WebRootValidationError.ReservedPackageFolder)]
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
        [InlineData("{path}/app/settings")]
        [InlineData("{path}/data/mysql")]
        public void StartupSanitizeFallsBackToDefaultRootWhenIniContainsInvalidRoot(string badRoot)
        {
            using var pkg = new TempPackage();
            pkg.Write("app/settings/simplewamp.ini", "[launcher]\nroot_directory=" + badRoot + "\n");
            var loaded = LauncherSettings.Load(pkg.Folder);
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
            next.RootDirectory = "{path}/components/mysql";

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
