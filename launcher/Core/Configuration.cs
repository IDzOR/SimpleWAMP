using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    public static class Configuration
    {
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Regex Placeholders = new Regex(@"\{(?:path|port|rootdir|mysqlport|php|phpini|phpconf|phpmyadmin|cacert|sqlmode|phperrors)\}", RegexOptions.CultureInvariant);

        private static readonly Regex PhpIniDirective = new Regex(@"^([ 	]*PHPIniDir[ 	]+[^\r\n]*)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private static readonly Regex OwnedStagingSuffix = new Regex(@"^\.[0-9a-f]{32}\.tmp(?:\.bak)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool NeedsPhpShortPath(string path)
        {
            foreach (char character in path)
                if (character > 127) return true;
            return false;
        }

        // Null means render the original configuration, not a partially usable alias.
        // Unexpected provider exceptions never break startup; log and fall back.
        public static string SelectPhpFolder(string folder, Func<string> shortPath, Func<string> junctionPath, Action<string> log = null)
        {
            if (!NeedsPhpShortPath(folder)) return null;
            var alias = TryProvider(shortPath, "8.3 short path", log);
            if (IsAsciiPath(alias)) return alias;
            alias = TryProvider(junctionPath, "junction", log);
            return IsAsciiPath(alias) ? alias : null;
        }

        private static string TryProvider(Func<string> provider, string kind, Action<string> log)
        {
            if (provider == null) return null;
            try { return provider(); }
            catch (Exception e)
            {
                log?.Invoke("PHP: " + kind + " provider failed unexpectedly: " + e.Message);
                return null;
            }
        }

        private static bool IsAsciiPath(string path) => !string.IsNullOrEmpty(path) && !NeedsPhpShortPath(path);

        public static string Render(string template, string folder, LauncherSettings settings, int port) =>
            Render(template, folder, settings, port, folder, null, false);

        private static string Render(string template, string folder, LauncherSettings settings, int port, string pathFolder, PhpEnvironment php, bool readByPhp)
        {
            bool aliased = !string.Equals(pathFolder, folder, StringComparison.Ordinal);
            // Templates append their own separator; even C:/ is a prefix (C:) here.
            var path = pathFolder.Replace('\\', '/').TrimEnd('/');
            var root = ResolveRoot(folder, settings.RootDirectory);
            return Placeholders.Replace(template, match =>
            {
                switch (match.Value)
                {
                    case "{path}": return path;
                    case "{port}": return port.ToString(CultureInfo.InvariantCulture);
                    case "{rootdir}":
                        int end = match.Index + match.Length;
                        // A bare drive/POSIX root must remain absolute; a template suffix supplies its separator.
                        return end < template.Length && (template[end] == '/' || template[end] == '\\') ? root.TrimEnd('/') : root;
                    case "{php}": return Slashes(php == null ? Under(PackageLayout.Relative.Php)
                        : readByPhp ? php.PhpFolderAlias : php.Php.Folder);
                    case "{phpini}": return Slashes(php == null ? Under(PackageLayout.Relative.Php)
                        : php.GeneratesOutside ? Under(PackageLayout.Relative.PhpGenerated) : php.PhpFolderAlias);
                    case "{phpconf}": return Slashes(php == null ? folder + "/" + PackageLayout.Relative.PhpApacheConf : php.ApacheConfigurationPath);
                    case "{phpmyadmin}": return Slashes(php == null ? folder + "/" + PackageLayout.Relative.PhpMyAdmin : php.PhpMyAdminFolder);
                    case "{cacert}": return Slashes(php == null ? Under(PackageLayout.Relative.Certificates)
                        : php.CertificatesPath(aliased ? pathFolder : null, folder));
                    // MariaDB rejects inexact values by default; an empty mode accepts them like old MySQL did.
                    case "{sqlmode}": return settings.StrictSql ? "# sql_mode: MariaDB default" : "sql_mode = \"\"";
                    case "{phperrors}": return settings.ShowPhpErrors ? "On" : "Off";
                    default: return settings.MariaDbPort.ToString(CultureInfo.InvariantCulture);
                }
            });

            string Under(string relative) => path + "/" + relative;
            string Slashes(string value) => value.Replace('\\', '/').TrimEnd('/');
        }

        public static string ResolveRoot(string folder, string rootDirectory)
        {
            var path = folder.Replace('\\', '/');
            var root = rootDirectory.Replace('\\', '/');
            if (root == "{path}") root = path;
            else if (root.StartsWith("{path}/", StringComparison.Ordinal)) root = path.TrimEnd('/') + root.Substring(6);
            else if (!root.StartsWith("/", StringComparison.Ordinal) && !Regex.IsMatch(root, @"^[A-Za-z]:/"))
                root = path.TrimEnd('/') + "/" + root;
            int unc = root.StartsWith("//", StringComparison.Ordinal) ? 2 : 0;
            root = root.Substring(0, unc) + Regex.Replace(root.Substring(unc), @"/+", "/");
            var trimmed = root.TrimEnd('/');
            return trimmed.Length == 0 || Regex.IsMatch(trimmed, @"^[A-Za-z]:$") ? root : trimmed;
        }

        public static bool TryStoreExistingRoot(string folder, string rootDirectory, out string stored) =>
            TryStoreExistingRoot(folder, rootDirectory, out stored, out _);

        public static bool TryStoreExistingRoot(string folder, string rootDirectory, out string stored, out WebRootValidationResult validation)
        {
            validation = WebRootValidator.Validate(folder, rootDirectory, checkExists: true);
            stored = validation.IsValid ? StoreRoot(folder, validation.ResolvedPath) : null;
            return stored != null;
        }

        public static string StoreRoot(string folder, string selection)
        {
            var package = Path.GetFullPath(folder).Replace('\\', '/').TrimEnd('/');
            var chosen = Path.GetFullPath(selection).Replace('\\', '/');
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(chosen.TrimEnd('/'), package, comparison)) return "{path}";
            return chosen.StartsWith(package + "/", comparison) ? "{path}" + chosen.Substring(package.Length).TrimEnd('/') : chosen;
        }

        public static void Generate(string folder, LauncherSettings settings, Encoding ansi = null, Action<string> fallback = null,
            string phpFolder = null, IFileSystem fileSystem = null, Action<int> sleep = null, PhpEnvironment php = null) =>
            WriteConfigs(folder, settings, false, ansi, fallback, phpFolder, fileSystem, sleep, php);

        // Writes only the files read by one server, so the other server may be running or starting.
        public static void GenerateFor(ServerKind kind, string folder, LauncherSettings settings, Encoding ansi = null,
            Action<string> fallback = null, string phpFolder = null, PhpEnvironment php = null) =>
            WriteConfigs(folder, settings, false, ansi, fallback, phpFolder, null, null, php, kind);

        public static void Save(string folder, LauncherSettings settings, Encoding ansi = null, Action<string> fallback = null,
            string phpFolder = null, IFileSystem fileSystem = null, Action<int> sleep = null, PhpEnvironment php = null) =>
            WriteConfigs(folder, settings, true, ansi, fallback, phpFolder, fileSystem, sleep, php);

        private static void WriteConfigs(string folder, LauncherSettings settings, bool save, Encoding ansi, Action<string> fallback,
            string phpFolder, IFileSystem fileSystem, Action<int> sleep, PhpEnvironment php, ServerKind? only = null)
        {
            var fs = fileSystem ?? FileIo.Default;
            var layout = new PackageLayout(folder);
            folder = layout.Folder;
            var files = new List<PendingFile>();
            if (only != ServerKind.MariaDb) Add("httpd.conf", layout.At(PackageLayout.Relative.ApacheConf), settings.ApachePort);
            if (only != ServerKind.Apache) Add("my.ini", layout.At(PackageLayout.Relative.MariaDbIni), settings.MariaDbPort);
            if (only != ServerKind.MariaDb) Add("php.ini", php?.IniPath ?? layout.At(PackageLayout.Relative.PhpIni), settings.ApachePort);
            if (save)
            {
                var settingsPath = layout.At(PackageLayout.Relative.SettingsIni);
                files.Add(new PendingFile(settingsPath, PreserveSettingsFormat(settingsPath, settings.Serialize(), fs, sleep), fs, sleep));
            }
            WriteFiles(files);
            if (save) CleanupLeftoverSettingsStagingFiles(layout.SettingsDir, fs);

            void Add(string template, string destination, int port)
            {
                var path = Path.Combine(layout.SettingsDir, template);
                byte[] bytes;
                try { bytes = FileIo.ReadAllBytesShared(path, fs, sleep); }
                catch (Exception e) when (IsIoError(e)) { throw FileError(path, e); }
                string text;
                try { text = Utf8.GetString(bytes).TrimStart('\uFEFF'); }
                catch (DecoderFallbackException e)
                {
                    if (ansi == null) throw new InvalidDataException("Template is not UTF-8: " + path, e);
                    text = ansi.GetString(bytes);
                    fallback?.Invoke(path);
                }
                if (php != null && template == "php.ini")
                {
                    if (php.GeneratesOutside)
                        files.Add(new PendingFile(php.ApacheConfigurationPath, php.CreateApacheConfiguration(text), fs, sleep));
                    text = php.AdaptIni(text);
                }
                // Only PHP consumes this alias. Leave Apache's load directives, roots and aliases alone.
                string output;
                if (phpFolder != null && template == "httpd.conf")
                {
                    var parts = PhpIniDirective.Split(text); // Odd elements are the captured PHPIniDir lines.
                    for (int i = 0; i < parts.Length; ++i)
                        parts[i] = Render(parts[i], folder, settings, port, i % 2 == 0 ? folder : phpFolder, php, false);
                    output = string.Concat(parts);
                }
                else output = Render(text, folder, settings, port, template == "php.ini" ? phpFolder ?? folder : folder, php, template == "php.ini");
                files.Add(new PendingFile(destination, output, fs, sleep));
            }
        }

        // Stage every output before replacing any. Restore earlier outputs if a later commit fails.
        private static void WriteFiles(List<PendingFile> files)
        {
            bool success = false;
            try
            {
                foreach (var file in files) file.Stage();
                foreach (var file in files) file.Commit();
                success = true;
            }
            catch (IOException failure)
            {
                var errors = new List<Exception> { failure };
                for (int i = files.Count - 1; i >= 0; i--)
                    try { files[i].Restore(); }
                    catch (IOException e) { errors.Add(e); }
                if (errors.Count != 1)
                    throw new IOException(failure.Message + " Rollback failed: " + errors[1].Message, new AggregateException(errors));
                throw;
            }
            finally { foreach (var file in files) file.Cleanup(success); }
        }

        private static string PreserveSettingsFormat(string path, string content, IFileSystem fs, Action<int> sleep)
        {
            if (!fs.Exists(path)) return content;
            byte[] original;
            try { original = FileIo.ReadAllBytesShared(path, fs, sleep); }
            catch (Exception e) when (IsIoError(e)) { throw FileError(path, e); }
            int newline = Array.IndexOf(original, (byte)'\n');
            if (newline >= 0)
            {
                string endings = newline > 0 && original[newline - 1] == (byte)'\r' ? "\r\n" : "\n";
                content = content.Replace("\r\n", "\n").Replace("\n", endings);
            }
            return original.Length >= 3 && original[0] == 0xef && original[1] == 0xbb && original[2] == 0xbf
                ? "\uFEFF" + content : content;
        }

        public static bool IsIoError(Exception e) => e is IOException || e is UnauthorizedAccessException;

        internal static IOException FileError(string path, Exception e) => new IOException(path + ": " + e.Message, e);

        internal static bool IsOwnedStagingArtifact(string fileName, string targetFileName)
        {
            if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(targetFileName)) return false;
            if (!fileName.StartsWith(targetFileName, StringComparison.OrdinalIgnoreCase)) return false;
            return OwnedStagingSuffix.IsMatch(fileName.Substring(targetFileName.Length));
        }

        private static void CleanupLeftoverSettingsStagingFiles(string settingsDir, IFileSystem fs)
        {
            try
            {
                if (!Directory.Exists(settingsDir)) return;
                foreach (var candidate in Directory.EnumerateFiles(settingsDir, "simplewamp.ini.*.tmp*"))
                {
                    if (!IsOwnedStagingArtifact(Path.GetFileName(candidate), "simplewamp.ini")) continue;
                    try { fs.Delete(candidate); }
                    catch (Exception e) when (IsIoError(e)) { /* Best-effort post-save cleanup. */ }
                }
            }
            catch (Exception e) when (IsIoError(e)) { /* Best-effort post-save cleanup. */ }
        }

        private sealed class PendingFile
        {
            private readonly string path, content, temp, backup;
            private readonly IFileSystem fs;
            private readonly Action<int> sleep;
            private bool committed, hadOriginal;

            internal PendingFile(string path, string content, IFileSystem fs, Action<int> sleep)
            {
                this.path = path;
                this.content = content;
                this.fs = fs;
                this.sleep = sleep;
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                backup = temp + ".bak";
            }

            internal void Stage() => AtPath(() =>
            {
                fs.CreateDirectory(Path.GetDirectoryName(path));
                FileIo.RetryOnSharingViolation(() => fs.WriteNew(temp, content, Utf8), sleep);
            });

            internal void Commit() => AtPath(() =>
            {
                FileIo.RetryOnSharingViolation(() =>
                {
                    if (fs.Exists(path))
                    {
                        hadOriginal = true;
                        fs.Replace(temp, path, backup);
                    }
                    else if (hadOriginal && fs.Exists(backup))
                    {
                        // A prior partial Replace already moved the original to backup before failing.
                        fs.Move(temp, path);
                    }
                    else
                    {
                        hadOriginal = false;
                        fs.Move(temp, path);
                    }
                }, sleep);
                committed = true;
            });

            internal void Restore()
            {
                if (!committed)
                {
                    if (!hadOriginal) return;
                    bool hasBackup;
                    try { hasBackup = fs.Exists(backup); }
                    catch (Exception e) when (IsIoError(e))
                    {
                        throw new IOException(path + ": " + e.Message + " (backup kept at " + backup + ")", e);
                    }
                    if (!hasBackup) return;
                }

                try
                {
                    FileIo.RetryOnSharingViolation(() =>
                    {
                        if (hadOriginal)
                        {
                            if (fs.Exists(path)) fs.Replace(backup, path, null);
                            else fs.Move(backup, path);
                        }
                        else if (fs.Exists(path))
                        {
                            fs.Delete(path);
                        }
                    }, sleep);
                    committed = false;
                }
                catch (Exception e) when (IsIoError(e))
                {
                    if (hadOriginal)
                        throw new IOException(path + ": " + e.Message + " (backup kept at " + backup + ")", e);
                    throw FileError(path, e);
                }
            }

            internal void Cleanup(bool success)
            {
                TryDelete(temp);
                // Only delete backup after a fully committed save. On failure, successful Restore
                // already moved/replaced backup back to path; if backup still exists it holds the original.
                if (success) TryDelete(backup);
            }

            private void TryDelete(string file)
            {
                try
                {
                    if (fs.Exists(file)) fs.Delete(file);
                }
                catch (Exception e) when (IsIoError(e)) { /* Do not hide the original error. */ }
            }

            private void AtPath(Action action)
            {
                try { action(); }
                catch (Exception e) when (IsIoError(e)) { throw FileError(path, e); }
            }
        }
    }
}
