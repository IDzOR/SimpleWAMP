using System;
using System.Globalization;
using System.IO;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class LauncherLog
    {
        private readonly string path;
        private readonly bool console;
        private readonly object gate = new object();
        internal bool WriteFailed => WriteError != null;
        internal string WriteError { get; private set; }

        internal LauncherLog(string folder, bool console)
        {
            this.console = console;
            path = new PackageLayout(folder).At(LogFiles.Launcher);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                LogFiles.Rotate(path);
            }
            catch (Exception e) when (Configuration.IsIoError(e))
            {
                throw Configuration.FileError(path, e);
            }
        }

        internal void Write(string message)
        {
            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) + " " + message;
            lock (gate)
            {
                try { File.AppendAllText(path, line + Environment.NewLine, Configuration.Utf8); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    WriteError = path + ": " + e.Message;
                    TryConsole(Console.Error, "Cannot write SimpleWAMP log: " + e.Message);
                }
                TryConsole(Console.Out, line);
            }
        }

        private void TryConsole(TextWriter writer, string line)
        {
            if (!console) return;
            try { writer.WriteLine(line); }
            catch (IOException) { /* A closed output pipe must not interrupt server shutdown. */ }
        }
    }
}
