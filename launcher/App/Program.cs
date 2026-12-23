using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool integrationWindow = args.Length == 2 && args[0] == "--ci-exit-event" && Guid.TryParseExact(args[1], "N", out _);
            bool headless = args.Length > 0 && !integrationWindow;
            LauncherLog log = null;
            LauncherSettings settings = null;
            var folder = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
            var culture = CultureInfo.CurrentUICulture;
            var text = Localizer.Load(folder, culture.TwoLetterISOLanguageName);
            try
            {
                if (headless) HeadlessConsole.Open();
                if (headless && args.Length == 2 && args[0] == "--render-screenshots")
                    return RenderScreenshots(folder, args[1]);

                // The default is the published password of the local development package.
                string password = "simplew";
                if (headless)
                {
                    if (args[0] != "--selftest" || (args.Length != 1 && (args.Length != 3 || args[1] != "--root-password")))
                    {
                        Console.Error.WriteLine("Usage: SimpleWAMP.exe --selftest [--root-password <pw>]");
                        return 1;
                    }
                    const string passwordVariable = "SIMPLEWAMP_SELFTEST_PASSWORD";
                    password = args.Length == 3 ? args[2] : (Environment.GetEnvironmentVariables()[passwordVariable] as string ?? password);
                    Environment.SetEnvironmentVariable(passwordVariable, null); // Do not pass it on to servers or tools.
                }

                using (var instance = new SingleInstance(folder))
                {
                    if (!instance.IsPrimary)
                    {
                        if (!headless) instance.Activate.Set();
                        else Console.Error.WriteLine("SimpleWAMP is already running from this folder.");
                        return headless ? 1 : 0;
                    }

                    log = new LauncherLog(folder, headless);
                    log.Write(LauncherVersion.Display(typeof(Program).Assembly) + " started");
                    if (log.WriteFailed) throw new IOException(log.WriteError);
                    string ansiIni = null;
                    settings = LauncherSettings.Load(folder, Encoding.Default, culture.Name, path => ansiIni = path);
                    text = Localizer.Load(folder, settings.Language);
                    var missingComponents = PackageValidator.Check(folder, PhpRuntime.Scan(folder));
                    if (missingComponents.Any(issue => PackageValidator.BlocksLauncherStartup(issue, headless)))
                        throw new InvalidOperationException(PackageValidator.FormatMessage(missingComponents, text));
                    var warnings = new List<string>();
                    // With auto-start, MariaDB reports this from its own start attempt instead.
                    if (missingComponents.Count > 0 && !settings.AutoStart)
                    {
                        var warning = PackageValidator.FormatMessage(missingComponents, text);
                        log.Write("Warning: " + warning);
                        warnings.Add(warning);
                    }
                    if (ansiIni != null) Warn("AnsiSettings", ansiIni);
                    bool rootChanged = !WebRootValidator.SanitizeForStartup(folder, settings, out _, out var rootFailure);
                    if (rootChanged)
                    {
                        if (settings.RootDirectory == null) throw new InvalidOperationException(text.Get("NoSafeWebRoot"));
                        var rootWarning = text.Format("InvalidRootStartupFallback", settings.RootDirectory);
                        log.Write("Warning: " + rootWarning + " (" + WebRootValidator.FormatError(rootFailure, text) + ")");
                        warnings.Add(rootWarning);
                    }
                    if (settings.ApachePort == settings.MariaDbPort) throw new InvalidOperationException(text.Get("DistinctPortsAtStartup"));
                    new PackageLayout(folder).EnsureRuntimeDirectories();
                    ComponentInstaller.RemoveLeftovers(folder);
                    // Outlive both server controllers so Apache can use the alias until it stops.
                    using var phpRuntime = new PhpRuntime(folder, log);
                    var php = phpRuntime.Resolve(settings.PhpBranch);
                    // Remember the PHP of a new copy, so that downloading another one never switches by itself.
                    bool phpChosen = settings.PhpBranch.Length == 0 && php != null;
                    if (phpChosen) settings.PhpBranch = php.Php.Branch;
                    log.Write("PHP " + php?.Php.Version + " from " + php?.Php.FolderName);
                    string phpWarning = phpRuntime.AliasUnavailable ? text.Format("PhpPathUnavailable", folder) : null;
                    if (phpWarning != null) log.Write("Warning: " + phpWarning);
                    if (rootChanged || (phpChosen && !headless))
                        Configuration.Save(folder, settings, Encoding.Default, path => Warn("AnsiTemplate", path), phpRuntime.PackageAlias, php: php);
                    else
                        Configuration.Generate(folder, settings, Encoding.Default, path => Warn("AnsiTemplate", path), phpRuntime.PackageAlias, php: php);

                    try { if (PhpMyAdminSecret.Ensure(folder)) log.Write("phpMyAdmin: created a new cookie key"); }
                    catch (Exception e) when (Configuration.IsIoError(e))
                    {
                        log.Write("Warning: phpMyAdmin cookie key could not be saved: " + e.Message); // It then uses a temporary key.
                    }

                    void Warn(string key, string path)
                    {
                        var warning = text.Format(key, path);
                        log.Write("Warning: " + warning);
                        warnings.Add(warning);
                    }
                    using (var apache = new ServerController(folder, ServerKind.Apache, settings.ApachePort, text, log))
                    using (var db = new ServerController(folder, ServerKind.MariaDb, settings.MariaDbPort, text, log))
                    {
                        apache.RotateLogs();
                        db.RotateLogs();
                        if (log.WriteFailed) throw new IOException(log.WriteError);
                        if (headless) return SelfTest.RunAsync(folder, settings, apache, db, log, password).GetAwaiter().GetResult();

                        InitializeWinForms(folder, log);
                        // Opt-in integration hook: wait on a per-run event created by the test. Ordinary launches have no exit event.
                        using (var exitSignal = integrationWindow ? EventWaitHandle.OpenExisting(@"Local\SimpleWAMP.CI.Exit." + args[1]) : null)
                        using (var window = new MainWindow(folder, settings, text, log, apache, db, instance.Activate, warnings, exitSignal,
                            phpRuntime: phpRuntime, phpWarning: phpWarning))
                        {
                            window.Run();
                            return window.ExitCode;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                var message = ComponentFailure.Describe(e, folder, settings, text);
                log?.Write("Error: " + message);
                if (!headless) WriteCrashLog(folder, log, e);
                if (headless || integrationWindow) Console.Error.WriteLine("Error: " + message);
                if (integrationWindow) Console.Error.WriteLine(e.ToString());
                if (!headless && !integrationWindow) MessageBox.Show(message, "SimpleWAMP", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void InitializeWinForms(string folder, LauncherLog log)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.ExceptionObject is Exception ex) WriteCrashLog(folder, log, ex);
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        }

        private static void WriteCrashLog(string folder, LauncherLog log, Exception e)
        {
            try
            {
                var detail = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} Unhandled exception:{Environment.NewLine}{e}{Environment.NewLine}";
                var logDir = new PackageLayout(folder).LogsDir;
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "crash.log"), detail, new UTF8Encoding(false));
                log?.Write("Crash: " + e.GetType().FullName + ": " + e.Message);
            }
            catch { /* Best-effort crash trace. */ }
            try { Console.Error.WriteLine(e.ToString()); } catch { }
        }

        private static int RenderScreenshots(string folder, string directory)
        {
            InitializeWinForms(folder, null);
            Directory.CreateDirectory(directory);
            foreach (var language in new[] { "en", "cs" })
            {
                var localizer = Localizer.Load(folder, language);
                foreach (var theme in new[] { "light", "dark" })
                foreach (int percent in new[] { 100, 150, 200 })
                {
                    var sample = new LauncherSettings { Theme = theme, Language = language };
                    using (var window = new MainWindow(folder, sample, localizer, null, null, null, null,
                        Array.Empty<string>(), previewScale: percent / 100.0))
                        window.RenderPages(directory, percent);
                }
            }
            Console.WriteLine("PASS: seven tray commands; generated 48 en/cs client-area images with simulated DPI scaling.");
            return 0;
        }
    }
}
