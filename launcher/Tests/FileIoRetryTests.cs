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
            public Func<string, string, Action, bool> OnMove { get; set; }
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
            public void Move(string sourceFileName, string destFileName)
            {
                Action proceed = () => inner.Move(sourceFileName, destFileName);
                if (OnMove == null || !OnMove(sourceFileName, destFileName, proceed))
                    proceed();
            }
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

        [Fact]
        public void SavePreservesOriginalWhenReplaceFailsBeforeRename()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            var originalIni = File.ReadAllBytes(iniPath);
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (!string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase)) return false;
                    throw new IOException("ReplaceFile failed before renaming original.");
                }
            };

            settings.ApachePort = 8092;
            Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: _ => { }));

            Assert.True(File.Exists(iniPath));
            Assert.Equal(originalIni, File.ReadAllBytes(iniPath));
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
            Assert.Empty(Directory.GetFiles(pkg.PathFor("settings"), "*.tmp*"));
        }

        [Theory]
        [InlineData(false)] // destination missing after original renamed to backup (Win32 1175/1176)
        [InlineData(true)]  // partial destination left behind while original is in backup
        public void SaveRestoresOriginalWhenReplaceFailsAfterRenamingOriginalToBackup(bool leavePartialDestination)
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            var originalIni = File.ReadAllBytes(iniPath);
            bool faultInjected = false;
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (!faultInjected && string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase) && bak != null)
                    {
                        faultInjected = true;
                        File.Move(dest, bak);
                        if (leavePartialDestination) File.WriteAllText(dest, "corrupt-partial");
                        throw new FakeSharingException("Unable to remove the file to be replaced (Win32 1176).", unchecked((int)0x80070498));
                    }
                    return false;
                }
            };

            settings.ApachePort = 8093;
            var ex = Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: _ => { }));
            Assert.Contains("1176", ex.Message);
            Assert.DoesNotContain("Rollback failed", ex.Message);

            // Original must be restored intact to iniPath, earlier files rolled back, no temp/bak left behind.
            Assert.True(File.Exists(iniPath));
            Assert.Equal(originalIni, File.ReadAllBytes(iniPath));
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
            Assert.Equal("3307|3307", File.ReadAllText(pkg.PathFor("mysql/my.ini")));
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("php/php.ini")));
            Assert.Empty(Directory.GetFiles(pkg.PathFor("settings"), "*.tmp*"));
        }

        [Fact]
        public void SavePreservesBackupAndReportsItsPathWhenReplaceAfterRenameAndRestoreBothFail()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            var originalIni = File.ReadAllBytes(iniPath);
            string createdBackup = null;
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase) && bak != null)
                    {
                        createdBackup = bak;
                        File.Move(dest, bak);
                        throw new IOException("ReplaceFile failed after backup rename.");
                    }
                    return false;
                },
                OnMove = (src, dest, proceed) =>
                {
                    if (createdBackup != null && string.Equals(src, createdBackup, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Restore move denied.");
                    return false;
                }
            };

            settings.ApachePort = 8094;
            var ex = Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: _ => { }));

            Assert.NotNull(createdBackup);
            Assert.Contains("Rollback failed", ex.Message);
            Assert.Contains(createdBackup, ex.Message);
            // Cleanup MUST NOT delete the backup when restore fails; original survives byte-for-byte.
            Assert.True(File.Exists(createdBackup));
            Assert.Equal(originalIni, File.ReadAllBytes(createdBackup));
            // Earlier committed files were still rolled back cleanly.
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
        }

        [Fact]
        public void SavePreservesBackupAndReportsItsPathWhenEarlierCommittedFileRestoreFails()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var httpdPath = pkg.PathFor("apache2/conf/httpd.conf");
            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            var originalHttpd = File.ReadAllBytes(httpdPath);
            string httpdBackup = null;
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (string.Equals(dest, httpdPath, StringComparison.OrdinalIgnoreCase) && bak != null)
                    {
                        httpdBackup = bak;
                        return false;
                    }
                    if (string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase) && bak != null)
                        throw new IOException("INI replace failed.");
                    if (string.Equals(dest, httpdPath, StringComparison.OrdinalIgnoreCase) && bak == null)
                        throw new IOException("HTTPD restore replace failed.");
                    return false;
                }
            };

            settings.ApachePort = 8096;
            var ex = Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: _ => { }));

            Assert.NotNull(httpdBackup);
            Assert.Contains("Rollback failed", ex.Message);
            Assert.Contains(httpdBackup, ex.Message);
            Assert.True(File.Exists(httpdBackup));
            Assert.Equal(originalHttpd, File.ReadAllBytes(httpdBackup));
        }

        [Fact]
        public void SaveHandlesMissingDestinationAndDeletesNewlyCreatedFilesOnLaterFailure()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = new LauncherSettings { ApachePort = 8088, MariaDbPort = 3309 };

            // 1. Missing destinations succeed via Move.
            Assert.False(File.Exists(pkg.PathFor("apache2/conf/httpd.conf")));
            Assert.False(File.Exists(pkg.PathFor("settings/simplewamp.ini")));
            Configuration.Save(pkg.Folder, settings);
            Assert.Equal("8088|3309", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
            Assert.True(File.Exists(pkg.PathFor("settings/simplewamp.ini")));

            // 2. Missing destination rolled back (deleted) if a later file fails.
            File.Delete(pkg.PathFor("apache2/conf/httpd.conf"));
            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("INI replace failed.");
                    return false;
                }
            };
            settings.ApachePort = 8097;
            Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: _ => { }));
            Assert.False(File.Exists(pkg.PathFor("apache2/conf/httpd.conf")));
        }

        [Fact]
        public void SaveFailsFastOnReadOnlyDestinationWithoutRetryAndPreservesOriginal()
        {
            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            var iniPath = pkg.PathFor("settings/simplewamp.ini");
            var originalIni = File.ReadAllBytes(iniPath);
            int attempts = 0;
            var delays = new List<int>();
            var fs = new InterceptingFileSystem
            {
                OnReplace = (src, dest, bak, proceed) =>
                {
                    if (!string.Equals(dest, iniPath, StringComparison.OrdinalIgnoreCase)) return false;
                    attempts++;
                    throw new UnauthorizedAccessException("Access to the path is denied (read-only).");
                }
            };

            settings.ApachePort = 8098;
            var ex = Assert.Throws<IOException>(() => Configuration.Save(pkg.Folder, settings, fileSystem: fs, sleep: delays.Add));
            Assert.Equal(1, attempts);
            Assert.Empty(delays);
            Assert.IsType<UnauthorizedAccessException>(ex.InnerException);
            Assert.Equal(originalIni, File.ReadAllBytes(iniPath));
            Assert.Equal("8080|3307", File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf")));
            Assert.Empty(Directory.GetFiles(pkg.PathFor("settings"), "*.tmp*"));
        }

        [Fact]
        public void SaveFlushesTempFileToDiskAndCleansOwnedLeftoverStagingArtifactsOnly()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string fileIoSource = File.ReadAllText(Path.Combine(repoRoot, "launcher", "Core", "FileIo.cs"));
            Assert.Contains("stream.Flush(flushToDisk: true);", fileIoSource, StringComparison.Ordinal);
            Assert.Equal(8, FileIo.DefaultMaxAttempts);
            Assert.Equal(25, FileIo.DefaultInitialDelayMs);
            Assert.Equal(250, FileIo.DefaultMaxDelayMs);

            using var pkg = new TempPackage();
            MakeTemplates(pkg);
            var settings = LauncherSettings.LoadOrImport(pkg.Folder);
            Configuration.Generate(pkg.Folder, settings);

            string ownedTmp = pkg.PathFor("settings/simplewamp.ini." + Guid.NewGuid().ToString("N") + ".tmp");
            string ownedBak = pkg.PathFor("settings/simplewamp.ini." + Guid.NewGuid().ToString("N") + ".tmp.bak");
            string unrelatedTmp = pkg.PathFor("settings/user-notes.tmp");
            string unrelatedBak = pkg.PathFor("settings/simplewamp.ini.bak");
            string badGuidTmp = pkg.PathFor("settings/simplewamp.ini.not-a-guid.tmp");
            File.WriteAllText(ownedTmp, "stale tmp");
            File.WriteAllText(ownedBak, "stale bak");
            File.WriteAllText(unrelatedTmp, "keep me");
            File.WriteAllText(unrelatedBak, "keep me too");
            File.WriteAllText(badGuidTmp, "keep me three");

            settings.ApachePort = 8089;
            Configuration.Save(pkg.Folder, settings);

            Assert.False(File.Exists(ownedTmp));
            Assert.False(File.Exists(ownedBak));
            Assert.True(File.Exists(unrelatedTmp));
            Assert.True(File.Exists(unrelatedBak));
            Assert.True(File.Exists(badGuidTmp));
        }

        private static void MakeTemplates(TempPackage pkg)
        {
            foreach (var name in new[] { "httpd.conf", "php.ini", "my.ini" })
                pkg.Write("settings/" + name, "{port}|{mysqlport}");
        }
    }
}
