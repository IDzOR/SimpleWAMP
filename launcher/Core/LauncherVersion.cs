using System;
using System.Reflection;

namespace SimpleWamp.Core
{
    public static class LauncherVersion
    {
        public static string AboutSuffix(string version) => "  v" + version;

        public static string Text(Assembly assembly) =>
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version.ToString(3);

        public static string Display(Assembly assembly) => "SimpleWAMP " + Text(assembly);

        public static string Display(Version version) => "SimpleWAMP " + version.ToString(3);
    }
}
