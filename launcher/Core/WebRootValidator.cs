using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    public enum WebRootValidationError
    {
        None = 0,
        Empty,
        EqualsPackage,
        AncestorOfPackage,
        ReservedPackageFolder,
        NotFound
    }

    public sealed class WebRootValidationResult
    {
        public WebRootValidationResult(WebRootValidationError error, string resolvedPath, string reservedFolder = null)
        {
            Error = error;
            ResolvedPath = resolvedPath;
            ReservedFolder = reservedFolder;
        }

        public WebRootValidationError Error { get; }
        public string ResolvedPath { get; }
        public string ReservedFolder { get; }
        public bool IsValid => Error == WebRootValidationError.None;
    }

    public sealed class WebRootValidationException : InvalidOperationException
    {
        public WebRootValidationException(WebRootValidationResult result)
            : base(result.Error.ToString())
        {
            Result = result;
        }

        public WebRootValidationResult Result { get; }
    }

    // Enforces binding web-root policy: forbids empty roots, the package folder itself, ancestors of the package,
    // and the package's own component/runtime folders so Apache never serves package internals.
    public static class WebRootValidator
    {
        private static readonly HashSet<string> ReservedPackageFolders =
            new HashSet<string>(PackageLayout.ReservedWebRoots, StringComparer.OrdinalIgnoreCase);

        private static readonly Regex DrivePrefix = new Regex(@"^[A-Za-z]:(?:/|$)", RegexOptions.CultureInvariant);

        public static WebRootValidationResult Validate(string packageFolder, string rootInput, bool checkExists = false)
        {
            if (string.IsNullOrWhiteSpace(rootInput))
                return new WebRootValidationResult(WebRootValidationError.Empty, null);

            string pkg = NormalizeCanonicalPath(packageFolder ?? string.Empty);
            string raw = rootInput.Trim().Replace('\\', '/');

            string combined;
            if (raw == "{path}" || raw.StartsWith("{path}/", StringComparison.Ordinal))
            {
                combined = pkg.TrimEnd('/') + raw.Substring(6);
                if (combined.Length == 0) combined = "/";
                else if (combined.Length == 2 && combined[1] == ':') combined += "/";
            }
            else if (raw.StartsWith("/", StringComparison.Ordinal) || DrivePrefix.IsMatch(raw))
            {
                combined = raw.Length == 2 && raw[1] == ':' ? raw + "/" : raw;
            }
            else
            {
                combined = (pkg.EndsWith("/", StringComparison.Ordinal) ? pkg : pkg + "/") + raw;
            }

            string cand = NormalizeCanonicalPath(combined);
            if (string.Equals(cand, pkg, StringComparison.OrdinalIgnoreCase))
                return new WebRootValidationResult(WebRootValidationError.EqualsPackage, cand);

            string candPrefix = cand.EndsWith("/", StringComparison.Ordinal) ? cand : cand + "/";
            if (pkg.StartsWith(candPrefix, StringComparison.OrdinalIgnoreCase))
                return new WebRootValidationResult(WebRootValidationError.AncestorOfPackage, cand);

            string pkgPrefix = pkg.EndsWith("/", StringComparison.Ordinal) ? pkg : pkg + "/";
            if (cand.StartsWith(pkgPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string rel = cand.Substring(pkgPrefix.Length);
                int slash = rel.IndexOf('/');
                string firstSegment = slash < 0 ? rel : rel.Substring(0, slash);
                string reserved = FindReservedFolder(firstSegment);
                if (reserved != null)
                    return new WebRootValidationResult(WebRootValidationError.ReservedPackageFolder, cand, reserved);
            }

            if (checkExists && !Directory.Exists(cand))
                return new WebRootValidationResult(WebRootValidationError.NotFound, cand);

            return new WebRootValidationResult(WebRootValidationError.None, cand);
        }

        // Returns an absolute, validated existing directory, or null if no safe directory is available.
        // All environment-dependent operations are supplied by the caller.
        public static string ResolveSafeRevertRoot(string packageFolder, string savedRoot, Func<string, bool> exists,
            Action<string> tryCreate, string documents, out WebRootValidationResult savedValidation)
        {
            var package = Path.GetFullPath(packageFolder);
            string saved = Candidate(savedRoot, out savedValidation);
            if (saved != null && exists(saved)) return saved;
            if (savedValidation.IsValid)
                savedValidation = new WebRootValidationResult(WebRootValidationError.NotFound, savedValidation.ResolvedPath);

            var packageRoot = ExistingOrCreate(Candidate(PackageLayout.DefaultRootSetting, out _));
            if (packageRoot != null) return packageRoot;
            if (string.IsNullOrWhiteSpace(documents) || !Path.IsPathRooted(documents)) return null;

            var userRoot = ExistingOrCreate(Candidate(new PackageLayout(Path.Combine(documents, "SimpleWAMP")).DefaultRoot, out _));
            if (userRoot != null) return userRoot;
            var last = Candidate(documents, out _);
            return last != null && exists(last) ? last : null;

            string ExistingOrCreate(string path)
            {
                if (path == null) return null;
                if (exists(path)) return path;
                tryCreate(path);
                return exists(path) ? path : null;
            }

            string Candidate(string input, out WebRootValidationResult validation)
            {
                validation = Validate(package, input);
                if (!validation.IsValid || validation.ResolvedPath.IndexOfAny(new[] { '\0', '*', '?', '<', '>', '|', '"' }) >= 0)
                    return null;
                try { return Path.GetFullPath(validation.ResolvedPath); }
                catch (ArgumentException) { return null; }
                catch (NotSupportedException) { return null; }
                catch (PathTooLongException) { return null; }
            }
        }

        public static string ResolveSafeRevertRoot(string packageFolder, string savedRoot, out WebRootValidationResult savedValidation) =>
            ResolveSafeRevertRoot(packageFolder, savedRoot, Directory.Exists, TryCreateRoot,
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify), out savedValidation);

        private static void TryCreateRoot(string path)
        {
            try { Directory.CreateDirectory(path); }
            catch (Exception e) when (Configuration.IsIoError(e) || e is System.Security.SecurityException) { }
        }

        public static string InitialBrowseFolder(string packageFolder, string rootInput) =>
            ResolveSafeRevertRoot(packageFolder, rootInput, out _);

        public static string InitialBrowseFolder(string packageFolder, string rootInput, Func<string, bool> exists,
            Action<string> tryCreate, string documents) =>
            ResolveSafeRevertRoot(packageFolder, rootInput, exists, tryCreate, documents, out _);

        public static bool SanitizeForStartup(string packageFolder, LauncherSettings settings, out string invalidRoot, out WebRootValidationResult failure,
            Func<string, bool> exists = null, Action<string> tryCreate = null, string documents = null)
        {
            invalidRoot = null;
            string safe = ResolveSafeRevertRoot(packageFolder, settings.RootDirectory, exists ?? Directory.Exists,
                tryCreate ?? TryCreateRoot, documents ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify), out failure);
            if (failure.IsValid) return true;
            invalidRoot = settings.RootDirectory;
            settings.RootDirectory = safe == null ? null : Configuration.StoreRoot(packageFolder, safe);
            return false;
        }

        public static string FormatError(WebRootValidationResult result, Localizer text)
        {
            if (result == null || result.IsValid || text == null) return string.Empty;
            switch (result.Error)
            {
                case WebRootValidationError.Empty: return text.Get("InvalidRootEmpty");
                case WebRootValidationError.EqualsPackage:
                case WebRootValidationError.AncestorOfPackage: return text.Get("InvalidRootPackage");
                case WebRootValidationError.ReservedPackageFolder: return text.Format("InvalidRootReserved", result.ReservedFolder ?? string.Empty);
                case WebRootValidationError.NotFound: return text.Get("InvalidRootMissing");
                default: return text.Get("InvalidRoot");
            }
        }

        private static string FindReservedFolder(string segment)
        {
            // A stream suffix can refer to the directory itself (e.g. ::$INDEX_ALLOCATION).
            int stream = segment.IndexOf(':');
            if (stream >= 0) segment = segment.Substring(0, stream);
            segment = segment.TrimEnd(' ', '.');
            if (ReservedPackageFolders.Contains(segment)) return segment.ToLowerInvariant();

            // Match the conventional DOS 8.3 prefix~N aliases, not similar long names.
            int tilde = segment.IndexOf('~');
            if (tilde <= 0 || tilde == segment.Length - 1 || segment.Length > 8 || segment[tilde + 1] == '0') return null;
            for (int i = tilde + 1; i < segment.Length; i++)
                if (segment[i] < '0' || segment[i] > '9') return null;
            int prefixLength = 8 - (segment.Length - tilde);
            string shortPrefix = segment.Substring(0, tilde);
            foreach (string reserved in ReservedPackageFolders)
                if (tilde == Math.Min(reserved.Length, prefixLength) && reserved.StartsWith(shortPrefix, StringComparison.OrdinalIgnoreCase))
                    return reserved;
            return null;
        }

        internal static string NormalizeCanonicalPath(string path)
        {
            string normalized = (path ?? string.Empty).Trim().Replace('\\', '/');
            if (normalized.Length == 0) return string.Empty;
            if (normalized.StartsWith("//?/", StringComparison.Ordinal) || normalized.StartsWith("//./", StringComparison.Ordinal))
            {
                string withoutDevicePrefix = normalized.Substring(4);
                if (withoutDevicePrefix.StartsWith("UNC/", StringComparison.OrdinalIgnoreCase))
                    normalized = "//" + withoutDevicePrefix.Substring(4);
                else if (DrivePrefix.IsMatch(withoutDevicePrefix))
                    normalized = withoutDevicePrefix;
            }

            string prefix;
            string rest;
            if (normalized.StartsWith("//", StringComparison.Ordinal))
            {
                prefix = "//";
                rest = normalized.Substring(2);
            }
            else if (DrivePrefix.IsMatch(normalized))
            {
                prefix = normalized.Substring(0, 2) + "/";
                rest = normalized.Length > 2 ? normalized.Substring(2) : string.Empty;
            }
            else if (normalized.StartsWith("/", StringComparison.Ordinal))
            {
                prefix = "/";
                rest = normalized.Substring(1);
            }
            else
            {
                prefix = string.Empty;
                rest = normalized;
            }

            bool windowsPath = prefix == "//" || (prefix.Length == 3 && prefix[1] == ':');
            var segments = new List<string>();
            foreach (var rawSeg in rest.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string segment = windowsPath ? rawSeg.TrimEnd(' ') : rawSeg;
                if (segment == ".") continue;
                if (segment == "..")
                {
                    if (segments.Count > 0 && segments[segments.Count - 1] != "..")
                        segments.RemoveAt(segments.Count - 1);
                    else if (prefix.Length == 0)
                        segments.Add("..");
                    continue;
                }
                if (windowsPath) segment = segment.TrimEnd(' ', '.');
                if (segment.Length > 0) segments.Add(segment);
            }

            if (segments.Count == 0) return prefix;
            return prefix + string.Join("/", segments);
        }
    }
}
