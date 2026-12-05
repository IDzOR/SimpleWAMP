using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SimpleWamp.Core
{
    public sealed class LauncherSettings
    {
        public int ApachePort { get; set; } = 8080;
        public int MariaDbPort { get; set; } = 3307;
        public string RootDirectory { get; set; } = "{path}/root";
        public string Language { get; set; } = "en";
        public bool AutoStart { get; set; } = true;
        public bool OpenBrowser { get; set; }
        public bool StartMinimized { get; set; }
        public bool CloseToTray { get; set; } = true;
        public string Theme { get; set; } = "system";

        public LauncherSettings Clone() => new LauncherSettings
        {
            ApachePort = ApachePort,
            MariaDbPort = MariaDbPort,
            RootDirectory = RootDirectory,
            Language = Language,
            AutoStart = AutoStart,
            OpenBrowser = OpenBrowser,
            StartMinimized = StartMinimized,
            CloseToTray = CloseToTray,
            Theme = Theme
        };

        public static LauncherSettings LoadOrImport(string folder, Encoding legacyEncoding = null, string uiLanguage = null,
            Action<string> fallback = null)
        {
            var current = Path.Combine(folder, "settings", "simplewamp.ini");
            if (File.Exists(current)) return ReadCurrent(current, legacyEncoding ?? Encoding.Default, fallback);
            var legacy = Path.Combine(folder, "settings", "usbwebserver.ini");
            var settings = new LauncherSettings { Language = DefaultLanguage(uiLanguage) };
            if (File.Exists(legacy)) ImportLegacy(settings, legacy, legacyEncoding);
            WriteNew(current, settings);
            return settings;
        }

        private static LauncherSettings ReadCurrent(string path, Encoding ansi, Action<string> fallback)
        {
            Ini source;
            try { source = Ini.Read(path); }
            catch (DecoderFallbackException)
            {
                source = Ini.Parse(File.ReadAllText(path, ansi));
                fallback?.Invoke(path);
            }
            return FromCurrent(source);
        }

        private static string DefaultLanguage(string uiLanguage) =>
            string.Equals(uiLanguage?.Split('-')[0], "cs", StringComparison.OrdinalIgnoreCase) ? "cs" : "en";

        public static string ValidatePorts(string apache, string mariaDb, out int apachePort, out int mariaDbPort)
        {
            apachePort = Port(apache, 0);
            mariaDbPort = Port(mariaDb, 0);
            return apachePort == 0 || mariaDbPort == 0 ? "PortRange" : apachePort == mariaDbPort ? "DistinctPorts" : null;
        }

        private static void ImportLegacy(LauncherSettings settings, string legacy, Encoding legacyEncoding)
        {
            Ini source;
            try { source = Ini.Read(legacy); }
            catch (DecoderFallbackException) when (legacyEncoding != null)
            {
                source = Ini.Parse(File.ReadAllText(legacy, legacyEncoding));
            }
            string General(string key) => source.Get("algemeen", key);
            var language = General("lang");
            if (language != null)
            {
                switch (language.ToLowerInvariant())
                {
                    case "czech": case "cesky": case "česky": case "čeština": language = "cs"; break;
                    case "english": language = "en"; break;
                }
            }
            settings.ApachePort = Port(source.Get("apache", "port"), settings.ApachePort);
            settings.MariaDbPort = Port(source.Get("mysql", "port"), settings.MariaDbPort);
            settings.RootDirectory = Text(General("root"), settings.RootDirectory);
            settings.Language = Localizer.LanguageCode(language) ?? settings.Language;
            settings.OpenBrowser = Flag(General("slocal"), Flag(General("local"), settings.OpenBrowser));
            settings.StartMinimized = Flag(General("hide"), settings.StartMinimized);
        }

        private static void WriteNew(string path, LauncherSettings settings)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, Configuration.Utf8))
                    writer.Write(settings.Serialize());
            }
            catch (Exception e) when (Configuration.IsIoError(e))
            {
                throw Configuration.FileError(path, e);
            }
        }

        internal string Serialize()
        {
            using (var writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                string FlagValue(bool value) => value ? "1" : "0";
                writer.WriteLine("[servers]");
                writer.WriteLine("apache_port=" + ApachePort.ToString(CultureInfo.InvariantCulture));
                writer.WriteLine("mariadb_port=" + MariaDbPort.ToString(CultureInfo.InvariantCulture));
                writer.WriteLine();
                writer.WriteLine("[launcher]");
                writer.WriteLine("root_directory=" + RootDirectory);
                writer.WriteLine("language=" + Language);
                writer.WriteLine("auto_start=" + FlagValue(AutoStart));
                writer.WriteLine("open_browser=" + FlagValue(OpenBrowser));
                writer.WriteLine("start_minimized=" + FlagValue(StartMinimized));
                writer.WriteLine("close_to_tray=" + FlagValue(CloseToTray));
                writer.WriteLine("theme=" + Theme);
                return writer.ToString();
            }
        }

        private static LauncherSettings FromCurrent(Ini ini)
        {
            string Launcher(string key) => ini.Get("launcher", key);
            return new LauncherSettings
            {
                ApachePort = Port(ini.Get("servers", "apache_port"), 8080),
                MariaDbPort = Port(ini.Get("servers", "mariadb_port"), 3307),
                RootDirectory = Text(Launcher("root_directory"), "{path}/root"),
                Language = Localizer.LanguageCode(Launcher("language")) ?? "en",
                AutoStart = Flag(Launcher("auto_start"), true),
                OpenBrowser = Flag(Launcher("open_browser"), false),
                StartMinimized = Flag(Launcher("start_minimized"), false),
                CloseToTray = Flag(Launcher("close_to_tray"), true),
                Theme = Text(Launcher("theme"), "system")
            };
        }

        private static int Port(string value, int fallback) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port > 0 && port <= 65535
                ? port : fallback;

        private static string Text(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

        private static bool Flag(string value, bool fallback)
        {
            switch (value?.ToLowerInvariant())
            {
                case "1": case "true": case "yes": case "on": return true;
                case "0": case "false": case "no": case "off": return false;
                default: return fallback;
            }
        }
    }
}
