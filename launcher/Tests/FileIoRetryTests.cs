using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class FileIoRetryTests
    {
        private sealed class FakeSharingException : IOException
        {
            public FakeSharingException(string message, int hresult) : base(message, hresult) { }
        }

        private sealed class InterceptingFileSystem : IFileSystem
        {
            private readonly IFileSystem inner;
            public Func<string, string, string, Action, bool> OnReplace { get; set; }
            public Func<string, Encoding, Func<string>, string> OnReadText { get; set; }
            public Func<string, Func<byte[]>, byte[]> OnReadBytes { get; set; }

            public InterceptingFileSystem(IFileSystem inner = null) => this.inner = inner ?? FileIo.Default;

            public bool Exists(string path) => inner.Exists(path);
            public void CreateDirectory(string path) => inner.CreateDirectory(path);
            public byte[] ReadAllBytesShared(string path) =>
                OnReadBytes != null ? OnReadBytes(path, () => inner.ReadAllBytesShared(path)) : inner.ReadAllBytesShared(path);
            public string ReadAllTextShared(string path, Encoding encoding) =>
                OnReadText != null ? OnReadText(path, encoding, () => inner.ReadAllTextShared(path, encoding)) : inner.ReadAllTextShared(path, encoding);
            public void WriteNew(string path, string content, Encoding encoding) => inner.WriteNew(path, content, encoding);
            public void Move(string sourceFileName, string destFileName) => inner.Move(sourceFileName, destFileName);
            public void Delete(string path) => inner.Delete(path);

            public void Replace(string sourceFileName, string destinationFileName, string destinationBackupFileName)
            {
                Action proceed = () => inner.Replace(sourceFileName, destinationFileName, destinationBackupFileName);
                if (OnReplace == null || !OnReplace(sourceFileName, destinationFileName, destinationBackupFileName, proceed))
                    proceed();
            }
        }

        [Fact]
        public void SaveRetriesTransientSharingViolationAndPersistsAtomically()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            int replaceAttempts = 0;
            var delays = new List<int>();
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (!string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase)) return false;
                    replaceAttempts++;
                    if (replaceAttempts <= 4)
                        throw new FakeSharingException("The process cannot access the file because it is being used by another process.", FileIo.SharingViolationHResult);
                    proceed();
                    return true;
                }
            };

            settings.Language = "cs";
            settings.ApachePort = 8091;
            Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: delays.Add);

            Assert.Equal(5, replaceAttempts);
            Assert.Equal(new[] { 25, 50, 100, 200 }, delays);
            var reloaded = LauncherSettings.LoadOrImport(pkg.Folder);
            Assert.Equal("cs", reloaded.Language);
            Assert.Equal(8091, reloaded.ApachePort);
            Assert.Empty(Directory.GetFiles(pkg.PathFor("settings"), "*.tmp*"));
        }

        [Fact]
        public void SaveRetriesTransientLockViolationAndSucceeds()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            int replaceAttempts = 0;
            var delays = new List<int>();
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (!string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase)) return false;
                    replaceAttempts++;
                    if (replaceAttempts <= 2)
                        throw new FakeSharingException("The process cannot access the file because another process has locked a portion of the file.", FileIo.LockViolationHResult);
                    proceed();
                    return true;
                }
            };

            settings.Theme = "dark";
            Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: delays.Add);

            Assert.Equal(3, replaceAttempts);
            Assert.Equal(new[] { 25, 50 }, delays);
            Assert.Equal("dark", LauncherSettings.LoadOrImport(pkg.Folder).Theme);
        }

        [Fact]
        public void SaveExhaustsRetryBudgetRollsBackAndSurfacesPackageFileError()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            int replaceAttempts = 0;
            var delays = new List<int>();
            const string osMessage = "The process cannot access the file because it is being used by another process.";
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (!string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase)) return false;
                    replaceAttempts++;
                    throw new FakeSharingException(osMessage, FileIo.SharingViolationHResult);
                }
            };

            settings.Language = "cs";
            settings.ApachePort = 8099;
            var ex = Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: delays.Add));

            Assert.Equal(FileIo.DefaultMaxAttempts, replaceAttempts);
            Assert.Equal(new[] { 25, 50, 100, 200, 250, 250, 250 }, delays);
            Assert.True(delays.Sum() <= 1500);
            Assert.True(Configuration.IsIoError(ex));
            Assert.Equal(iniPath + ": " + osMessage, ex.Message);

            var text = Localizer.Load(pkg.Folder, "en");
            var formatted = text.Format("FileOperationFailed", ex.Message);
            Assert.StartsWith("Cannot read or write package files.", formatted);
            Assert.Contains(iniPath + ": " + osMessage, formatted);

            // Atomic rollback must have restored earlier config files and left original settings intact.
            Assert.Equal("en", LauncherSettings.LoadOrImport(pkg.Folder).Language);
            Assert.Equal(8080, LauncherSettings.LoadOrImport(pkg.Folder).ApachePort);
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
            Assert.Equal("3307|3307", File.ReadAllText(pkg.PathFor("mysql/my.ini")));
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("php/php.ini")));
            Assert.Empty(Directory.GetFiles(pkg.PathFor("settings"), "*.tmp*"));
        }

        [Fact]
        public void SaveDoesNotRetryNonSharingIoErrors()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            int attempts = 0;
            var delays = new List<int>();
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (!string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase)) return false;
                    attempts++;
                    throw new FakeSharingException("There is not enough space on the disk.", unchecked((int)0x80070070));
                }
            };

            settings.ApachePort = 8095;
            Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: delays.Add));
            Assert.Equal(1, attempts);
            Assert.Empty(delays);
        }

        [Fact]
        public void LoadOrImportReadsIniWithSharedReadWriteDeleteWhileAnotherHandleIsOpen()
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/simplewamp.ini", "[servers]\napache_port=8123\nmariadb_port=3456\n[launcher]\nlanguage=cs\n");
            var iniPath = pkg.PathFor("settings/simplewamp.ini");

            using (var concurrent = new FileStream(iniPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            {
                var loaded = LauncherSettings.LoadOrImport(pkg.Folder);
                Assert.Equal(8123, loaded.ApachePort);
                Assert.Equal(3456, loaded.MariaDbPort);
                Assert.Equal("cs", loaded.Language);
            }
        }

        [Fact]
        public async Task LoadOrImportRetriesRealExclusiveLockReleasedWithinBudget()
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/simplewamp.ini", "[servers]\napache_port=8234\n[launcher]\nlanguage=cs\n");
            var iniPath = pkg.PathFor("settings/simplewamp.ini");

            var locked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var holder = Task.Run(async () =>
            {
                using (new FileStream(iniPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    locked.SetResult(true);
                    await Task.Delay(70);
                }
            });

            await locked.Task;
            var loaded = LauncherSettings.LoadOrImport(pkg.Folder);
            await holder;

            Assert.Equal(8234, loaded.ApachePort);
            Assert.Equal("cs", loaded.Language);
        }

        [Fact]
        public void LoadOrImportSurfacesIoErrorWhenRealExclusiveLockOutlastsBudget()
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/simplewamp.ini", "[servers]\napache_port=8234\n");
            var iniPath = pkg.PathFor("settings/simplewamp.ini");

            var delays = new List<int>();
            using (new FileStream(iniPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var ex = Assert.Throws<IOException>(() => LauncherSettings.LoadOrImport(pkg.Folder, sleep: delays.Add));
                Assert.True(Configuration.IsIoError(ex));
                var formatted = Localizer.Load(pkg.Folder, "en").Format("FileOperationFailed", ex.Message);
                Assert.StartsWith("Cannot read or write package files.", formatted);
            }

            Assert.Equal(new[] { 25, 50, 100, 200, 250, 250, 250 }, delays);
        }

        [Fact]
        public void AnsiFallbackAndTemplateReadsRetryTransientSharingViolations()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            File.WriteAllBytes(iniPath, Encoding.Latin1.GetBytes("[launcher]\nroot_directory={path}/Caf\u00e9\n"));

            int ansiAttempts = 0;
            int templateAttempts = 0;
            var fs = new InterceptingFileSystem
            {
                OnReadText = (path, enc, proceed) =>
                {
                    if (string.Equals(path, iniPath, StringComparison.OrdinalIgnoreCase) && Equals(enc, Encoding.Latin1))
                    {
                        ansiAttempts++;
                        if (ansiAttempts == 1)
                            throw new FakeSharingException("sharing", FileIo.SharingViolationHResult);
                    }
                    return proceed();
                },
                OnReadBytes = (path, proceed) =>
                {
                    if (path.EndsWith("httpd.conf", StringComparison.OrdinalIgnoreCase))
                    {
                        templateAttempts++;
                        if (templateAttempts == 1)
                            throw new FakeSharingException("sharing", FileIo.SharingViolationHResult);
                    }
                    return proceed();
                }
            };

            var warnings = new List<string>();
            var loaded = LauncherSettings.LoadOrImport(pkg.Folder, Encoding.Latin1, fallback: warnings.Add, fileSystem: fs, sleep: _ => { });
            Assert.Equal("{path}/Caf\u00e9", loaded.RootDirectory);
            Assert.Equal(2, ansiAttempts);
            Assert.Single(warnings);

            Configuration.Generate(pkg.Folder, loaded, fileSystem: fs, sleep: _ => { });
            Assert.Equal(2, templateAttempts);
        }

        [Fact]
        public void IsTransientSharingViolationClassifiesErrorsAccurately()
        {
            Assert.True(FileIo.IsTransientSharingViolation(new FakeSharingException("sharing", FileIo.SharingViolationHResult)));
            Assert.True(FileIo.IsTransientSharingViolation(new FakeSharingException("lock", FileIo.LockViolationHResult)));
            Assert.False(FileIo.IsTransientSharingViolation(new FileNotFoundException("missing")));
            Assert.False(FileIo.IsTransientSharingViolation(new DirectoryNotFoundException("missing dir")));
            Assert.False(FileIo.IsTransientSharingViolation(new UnauthorizedAccessException("denied")));
            Assert.False(FileIo.IsTransientSharingViolation(new FakeSharingException("disk full", unchecked((int)0x80070070))));
            Assert.False(FileIo.IsTransientSharingViolation(null));
        }

        private static void MakeTemplates(TempPackage pkg)
        {
            foreach (var name in new[] { "httpd.conf", "php.ini", "my.ini" })
                pkg.Write("settings/" + name, "{port}|{mysqlport}");
        }
    }
}
