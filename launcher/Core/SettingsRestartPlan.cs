using System;

namespace SimpleWamp.Core
{
    public sealed class SettingsRestartPlan
    {
        private SettingsRestartPlan(bool stopApache, bool reloadApache, bool restartMariaDb)
        {
            StopApache = stopApache;
            ReloadApache = reloadApache;
            RestartMariaDb = restartMariaDb;
        }

        public bool StopApache { get; }
        public bool ReloadApache { get; }
        public bool RestartMariaDb { get; }

        public static SettingsRestartPlan ForSave(string folder, LauncherSettings previous, LauncherSettings choice,
            bool apacheHasProcesses, bool mariaDbHasProcesses, bool apacheCanReload = true)
        {
            bool apachePortChanged = previous.ApachePort != choice.ApachePort;
            bool rootChanged = !string.Equals(Configuration.ResolveRoot(folder, previous.RootDirectory),
                Configuration.ResolveRoot(folder, choice.RootDirectory), StringComparison.OrdinalIgnoreCase);
            bool reload = apacheHasProcesses && rootChanged && !apachePortChanged && apacheCanReload;
            bool stop = apacheHasProcesses && (apachePortChanged || (rootChanged && !apacheCanReload));
            return new SettingsRestartPlan(stop, reload, mariaDbHasProcesses && previous.MariaDbPort != choice.MariaDbPort);
        }
    }
}
