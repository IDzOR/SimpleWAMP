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
        private static readonly HashSet<string> ReservedPackageFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "settings", "mysql", "apache2", "php", "phpmyadmin", "logs", "tmp"
        };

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
                if (ReservedPackageFolders.Contains(firstSegment))
                    return new WebRootValidationResult(WebRootValidationError.ReservedPackageFolder, cand, firstSegment.ToLowerInvariant());
            }

            if (checkExists && !Directory.Exists(cand))
                return new WebRootValidationResult(WebRootValidationError.NotFound, cand);

            return new WebRootValidationResult(WebRootValidationError.None, cand);
        }

        public static bool SanitizeForStartup(string packageFolder, LauncherSettings settings, out string invalidRoot, out WebRootValidationResult failure)
        {
            invalidRoot = null;
            failure = Validate(packageFolder, settings?.RootDirectory, checkExists: false);
            if (failure.IsValid) return true;
            invalidRoot = settings?.RootDirectory;
            if (settings != null) settings.RootDirectory = "{path}/root";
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

        internal static string NormalizeCanonicalPath(string path)
        {
            string normalized = (path ?? string.Empty).Trim().Replace('\\', '/');
            if (normalized.Length == 0) return string.Empty;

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

            var segments = new List<string>();
            foreach (var rawSeg in rest.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (rawSeg == ".") continue;
                if (rawSeg == "..")
                {
                    if (segments.Count > 0 && segments[segments.Count - 1] != "..")
                        segments.RemoveAt(segments.Count - 1);
                    else if (prefix.Length == 0)
                        segments.Add("..");
                    continue;
                }
                segments.Add(rawSeg);
            }

            if (segments.Count == 0) return prefix;
            return prefix + string.Join("/", segments);
        }
    }
}
