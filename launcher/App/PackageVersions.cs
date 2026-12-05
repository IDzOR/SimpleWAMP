using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal static class PackageVersions
    {
        private static readonly string[,] Components =
        {
            { "Apache", "apache", "apache2/bin/httpd.exe" }, { "PHP", "php", "php/php.exe" },
            { "MariaDB", "mariadb", "mysql/bin/mariadbd.exe" }, { "phpMyAdmin", "pma", null },
            { "VC++ runtime", null, "apache2/bin/vcruntime140.dll" }
        };

        internal static IEnumerable<KeyValuePair<string, string>> Read(string folder)
        {
            var versions = new Dictionary<string, string>(StringComparer.Ordinal);
            string vc = null;
            try
            {
                foreach (var line in File.ReadLines(Path.Combine(folder, "BUILD-INFO.txt")))
                {
                    var match = Regex.Match(line, @"^(apache|php|mariadb|pma)\s+(\S+)");
                    if (match.Success) versions[match.Groups[1].Value] = match.Groups[2].Value;
                    const string label = "VC++ runtime (app-local): ";
                    if (line.StartsWith(label, StringComparison.Ordinal)) vc = line.Substring(label.Length).Trim();
                }
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { /* Fall back to PE versions. */ }

            for (int i = 0; i < Components.GetLength(0); i++)
            {
                var key = Components[i, 1];
                var file = Components[i, 2];
                var version = key == null ? vc : versions.TryGetValue(key, out var value) ? value : null;
                if (version == null && file != null)
                {
                    try
                    {
                        var info = FileVersionInfo.GetVersionInfo(Path.Combine(folder, file));
                        version = info.FileVersion ?? info.ProductVersion;
                    }
                    catch (Exception e) when (Configuration.IsIoError(e)) { }
                }
                if (version == null && key == "pma") version = PhpMyAdminRelease(folder);
                yield return new KeyValuePair<string, string>(Components[i, 0], version);
            }
        }
        private static string PhpMyAdminRelease(string folder)
        {
            const string prefix = "RELEASE-DATE-";
            try
            {
                return Directory.EnumerateFiles(Path.Combine(folder, "phpmyadmin"), prefix + "*")
                    .Select(Path.GetFileName)
                    .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(name => name.Substring(prefix.Length))
                    .FirstOrDefault(version => Regex.IsMatch(version, @"\A\d+\.\d+\.\d+[0-9A-Za-z.+-]*\z"));
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { return null; }
        }
    }
}
