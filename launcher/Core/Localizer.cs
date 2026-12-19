using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    public sealed class Localizer
    {
        private static readonly Ini BuiltIn = ReadBuiltIn();
        private readonly Ini selected;
        private readonly Ini english;

        private Localizer(Ini selected, Ini english)
        {
            this.selected = selected;
            this.english = english;
        }

        private static Ini ReadBuiltIn()
        {
            using (var stream = typeof(Localizer).Assembly.GetManifestResourceStream("SimpleWamp.English.ini"))
            using (var reader = new StreamReader(stream, Configuration.Utf8))
                return Ini.Parse(reader.ReadToEnd());
        }

        public static Localizer Load(string folder, string code)
        {
            code = LanguageCode(code);
            var lang = new PackageLayout(folder).LangDir;
            return new Localizer(code == "en" || code == null ? null : Read(code), Read("en"));

            Ini Read(string language)
            {
                try { return Ini.Read(Path.Combine(lang, language + ".ini")); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is DecoderFallbackException)
                {
                    return null;
                }
            }
        }

        internal static string LanguageCode(string value) =>
            value != null && Regex.IsMatch(value, @"\A[A-Za-z]{2,3}(?:[-_][A-Za-z0-9]{2,8})*\z", RegexOptions.CultureInvariant)
                ? value.ToLowerInvariant() : null;

        private static string Text(Ini ini, string key)
        {
            var value = ini?.Get("strings", key);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        public string Get(string key) => Text(selected, key) ?? Text(english, key) ?? Text(BuiltIn, key) ?? key;

        public string Format(string key, params object[] args)
        {
            foreach (var ini in new[] { selected, english, BuiltIn })
            {
                var value = Text(ini, key);
                if (value == null) continue;
                try { return string.Format(CultureInfo.InvariantCulture, value, args); }
                catch (FormatException) { /* A broken translation must not hide an error. */ }
            }
            return key;
        }

        public string PortConflict(int port, string executable, int? pid) => pid.HasValue
            ? Format("PortConflict", port, executable ?? Get("UnknownOwner"), pid.Value)
            : Format("PortUnavailable", port);

        public string PortConflictShort(int port, string executable, int? pid) => pid.HasValue
            ? Format("PortConflictShort", port, executable ?? Get("UnknownOwner"), pid.Value)
            : Format("PortUnavailableShort", port);
    }
}
