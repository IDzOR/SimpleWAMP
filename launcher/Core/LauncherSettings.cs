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

        public static LauncherSettings LoadOrImport(string folder, Encoding legacyEncoding = null)
        {
            var current = Path.Combine(folder, "settings", "simplewamp.ini");
            if (File.Exists(current)) return FromCurrent(Ini.Read(current));
            var legacy = Path.Combine(folder, "settings", "usbwebserver.ini");
            var settings = File.Exists(legacy) ? FromLegacy(legacy, legacyEncoding) : new LauncherSettings();
            WriteNew(current, settings);
            return settings;
        }

        private static LauncherSettings FromLegacy(string legacy, Encoding legacyEncoding)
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
            var settings = new LauncherSettings();
            settings.ApachePort = Port(source.Get("apache", "port"), settings.ApachePort);
            settings.MariaDbPort = Port(source.Get("mysql", "port"), settings.MariaDbPort);
            settings.RootDirectory = Text(General("root"), settings.RootDirectory);
            settings.Language = Localizer.LanguageCode(language) ?? settings.Language;
            settings.OpenBrowser = Flag(General("slocal"), Flag(General("local"), settings.OpenBrowser));
            settings.StartMinimized = Flag(General("hide"), settings.StartMinimized);
            return settings;
        }

        private static void WriteNew(string path, LauncherSettings settings)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, Configuration.Utf8))
            {
                string FlagValue(bool value) => value ? "1" : "0";
                writer.WriteLine("[servers]");
                writer.WriteLine("apache_port=" + settings.ApachePort.ToString(CultureInfo.InvariantCulture));
                writer.WriteLine("mariadb_port=" + settings.MariaDbPort.ToString(CultureInfo.InvariantCulture));
                writer.WriteLine();
                writer.WriteLine("[launcher]");
                writer.WriteLine("root_directory=" + settings.RootDirectory);
                writer.WriteLine("language=" + settings.Language);
                writer.WriteLine("auto_start=" + FlagValue(settings.AutoStart));
                writer.WriteLine("open_browser=" + FlagValue(settings.OpenBrowser));
                writer.WriteLine("start_minimized=" + FlagValue(settings.StartMinimized));
                writer.WriteLine("close_to_tray=" + FlagValue(settings.CloseToTray));
                writer.WriteLine("theme=" + settings.Theme);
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
