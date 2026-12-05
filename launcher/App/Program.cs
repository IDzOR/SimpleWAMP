using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool headless = args.Length > 0;
            LauncherLog log = null;
            try
            {
                if (headless) HeadlessConsole.Open();
                // The default is the public password of the local development package, not a secret.
                string password = "usbw";
                if (headless)
                {
                    if (args[0] != "--selftest" || (args.Length != 1 && (args.Length != 3 || args[1] != "--root-password")))
                    {
                        Console.Error.WriteLine("Usage: SimpleWAMP.exe --selftest [--root-password <pw>]");
                        return 1;
                    }
                    if (args.Length == 3) password = args[2];
                }

                var folder = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                using (var instance = new SingleInstance(folder))
                {
                    if (!instance.IsPrimary)
                    {
                        if (!headless) instance.Activate.Set();
                        else Console.Error.WriteLine("SimpleWAMP is already running from this folder.");
                        return headless ? 1 : 0;
                    }

                    log = new LauncherLog(folder, headless);
                    log.Write("SimpleWAMP started");
                    var settings = LauncherSettings.LoadOrImport(folder, Encoding.Default);
                    var text = Localizer.Load(folder, settings.Language);
                    if (settings.ApachePort == settings.MariaDbPort) throw new InvalidOperationException(text.Get("DistinctPorts"));
                    Configuration.Generate(folder, settings);
                    using (var apache = new ServerController(folder, ServerKind.Apache, settings.ApachePort, text, log))
                    using (var db = new ServerController(folder, ServerKind.MariaDb, settings.MariaDbPort, text, log))
                    {
                        apache.RotateLogs();
                        db.RotateLogs();
                        if (headless) return SelfTest.RunAsync(folder, settings, apache, db, log, password).GetAwaiter().GetResult();

                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        using (var window = new MainWindow(folder, settings, text, log, apache, db, instance.Activate))
                            Application.Run(window);
                        return 0;
                    }
                }
            }
            catch (Exception e)
            {
                if (log != null) log.Write("Error: " + e.Message);
                else if (headless) Console.Error.WriteLine(e.Message);
                if (!headless) MessageBox.Show(e.Message, "SimpleWAMP", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
