using System;
using System.Collections.Generic;
using System.Diagnostics;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal static class PackageVersions
    {
        internal static IReadOnlyList<KeyValuePair<string, string>> Read(string folder) =>
            ComponentVersions.Read(folder, ReadPeVersion);

        private static string ReadPeVersion(string path)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                return !string.IsNullOrWhiteSpace(info.FileVersion) ? info.FileVersion : info.ProductVersion;
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { return null; }
        }
    }
}
