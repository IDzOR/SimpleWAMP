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
        public bool AnyRestart => StopApache || ReloadApache || RestartMariaDb;

        public static SettingsRestartPlan ForSave(string folder, LauncherSettings previous, LauncherSettings choice,
            bool apacheHasProcesses, bool mariaDbHasProcesses, bool apacheCanReload = true)
        {
            bool apachePortChanged = previous.ApachePort != choice.ApachePort;
            bool mariaDbPortChanged = previous.MariaDbPort != choice.MariaDbPort;
            bool rootChanged = !string.Equals(Configuration.ResolveRoot(folder, previous.RootDirectory),
                Configuration.ResolveRoot(folder, choice.RootDirectory), StringComparison.OrdinalIgnoreCase);
            // D-R3-12: changing the MariaDB port also reloads Apache gracefully so PHP mysqli.default_port updates.
            bool apacheNeedsRefresh = rootChanged || mariaDbPortChanged;
            bool reload = apacheHasProcesses && apacheNeedsRefresh && !apachePortChanged && apacheCanReload;
            bool stop = apacheHasProcesses && (apachePortChanged || (apacheNeedsRefresh && !apacheCanReload));
            return new SettingsRestartPlan(stop, reload, mariaDbHasProcesses && mariaDbPortChanged);
        }
    }
}
