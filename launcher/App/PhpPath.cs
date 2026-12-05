using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class PhpPath : IDisposable
    {
        private PhpJunction junction;
        internal string Alias { get; }
        internal bool Unavailable { get; }

        internal PhpPath(string folder, LauncherLog log)
        {
            if (!Configuration.NeedsPhpShortPath(folder)) return;
            try
            {
                var path = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                uint codePage = GetACP();
                log.Write($"PHP: system ANSI code page {codePage}; package path representable: {CanEncode(path, (int)codePage)}");
                Alias = Configuration.SelectPhpFolder(path, () => TryShortPath(path, log), () =>
                {
                    junction = PhpJunction.TryOpen(path, log);
                    return junction?.Path;
                }, log.Write);
            }
            catch (Exception e)
            {
                // R-1 / F-04: never break startup on any unexpected alias error.
                log.Write("PHP: unexpected alias error: " + e.Message);
                junction?.Dispose();
                junction = null;
                Alias = null;
            }
            Unavailable = Alias == null;
            if (Unavailable) log.Write("PHP: no ASCII 8.3 or junction path available; keeping original paths");
        }

        private static bool CanEncode(string path, int codePage)
        {
            try
            {
                var encoding = Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                return encoding.GetString(encoding.GetBytes(path)) == path;
            }
            catch (ArgumentException) { return false; } // Includes EncoderFallbackException.
            catch (NotSupportedException) { return false; }
        }

        private static string TryShortPath(string path, LauncherLog log)
        {
            // Pass the existing package directory, not an output file which might not exist yet.
            uint size = GetShortPathName(path, null, 0);
            if (size != 0 && size <= 32768)
            {
                var buffer = new StringBuilder((int)size);
                uint written = GetShortPathName(path, buffer, size);
                if (written != 0 && written < size)
                {
                    var alias = buffer.ToString();
                    if (!Configuration.NeedsPhpShortPath(alias) && Directory.Exists(alias))
                    {
                        log.Write("PHP: using ASCII 8.3 package path: " + alias);
                        return alias;
                    }
                }
            }
            // Even a partially abbreviated path can still contain a non-ASCII ancestor.
            log.Write("PHP: no ASCII 8.3 package path available");
            return null;
        }

        public void Dispose() => junction?.Dispose();

        [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint size);
        [DllImport("kernel32.dll")]
        private static extern uint GetACP();
    }
}
