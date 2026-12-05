using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimpleWamp.Core
{
    public sealed class MissingComponent
    {
        public MissingComponent(string component, string relativePath)
        {
            Component = component;
            RelativePath = relativePath;
        }

        public string Component { get; }
        public string RelativePath { get; }
    }

    // Startup sanity check for manual component swap support: reports missing required files cleanly instead of crashing.
    public static class PackageValidator
    {
        public static IReadOnlyList<MissingComponent> Check(string folder)
        {
            var missing = new List<MissingComponent>();
            CheckFile("Apache", "apache2/bin/httpd.exe");
            CheckFile("PHP", "php/php.exe");
            CheckDirectory("PHP", "php/ext");
            CheckFile("MariaDB", "mysql/bin/mariadbd.exe");
            CheckFile("phpMyAdmin", "phpmyadmin/index.php");
            return missing;

            void CheckFile(string name, string relative)
            {
                if (!File.Exists(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar))))
                    missing.Add(new MissingComponent(name, relative));
            }

            void CheckDirectory(string name, string relative)
            {
                if (!Directory.Exists(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar))))
                    missing.Add(new MissingComponent(name, relative));
            }
        }

        public static string FormatMessage(IReadOnlyList<MissingComponent> missing, Localizer text)
        {
            var list = string.Join("; ", missing.Select(m => text.Format("ComponentMissing", m.Component, m.RelativePath)));
            return text.Format("MissingComponents", list);
        }
    }
}
