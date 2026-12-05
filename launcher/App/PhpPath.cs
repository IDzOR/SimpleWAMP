using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal static class PhpPath
    {
        internal static string GetAlias(string folder, LauncherLog log, Action unavailable)
        {
            if (!Configuration.NeedsPhpShortPath(folder)) return null;
            // Pass the existing package directory, not an output file which might not exist yet.
            var path = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            uint size = GetShortPathName(path, null, 0);
            if (size != 0 && size <= 32768)
            {
                var buffer = new StringBuilder((int)size);
                uint written = GetShortPathName(path, buffer, size);
                if (written != 0 && written < size)
                {
                    var alias = buffer.ToString();
                    if (!Configuration.NeedsPhpShortPath(alias))
                    {
                        log.Write("PHP: using ASCII 8.3 package path: " + alias);
                        return alias;
                    }
                }
            }
            // Even a partially abbreviated path can still contain a non-ASCII ancestor.
            log.Write("PHP: no ASCII 8.3 package path available");
            unavailable();
            return null;
        }

        [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint size);
    }
}
