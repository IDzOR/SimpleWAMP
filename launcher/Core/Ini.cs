using System;
using System.Collections.Generic;
using System.IO;

namespace SimpleWamp.Core
{
    public sealed class Ini
    {
        private readonly Dictionary<string, Dictionary<string, string>> sections =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public static Ini Parse(string text)
        {
            var ini = new Ini();
            var section = string.Empty;
            using (var reader = new StringReader(text.TrimStart('\uFEFF')))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                    if (line[0] == '[' && line[line.Length - 1] == ']')
                    {
                        section = line.Substring(1, line.Length - 2).Trim();
                        continue;
                    }
                    int equals = line.IndexOf('=');
                    if (equals < 1) continue;
                    if (!ini.sections.TryGetValue(section, out var keys))
                        ini.sections[section] = keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var value = line.Substring(equals + 1).Trim();
                    if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                        value = value.Substring(1, value.Length - 2);
                    keys[line.Substring(0, equals).Trim()] = value;
                }
            }
            return ini;
        }

        public static Ini Read(string path) => Read(path, null, null);

        public static Ini Read(string path, IFileSystem fileSystem, Action<int> sleep = null) =>
            Parse(FileIo.ReadAllTextShared(path, Configuration.Utf8, fileSystem, sleep));

        public string Get(string section, string key) =>
            sections.TryGetValue(section, out var keys) && keys.TryGetValue(key, out var value) ? value : null;
    }
}
