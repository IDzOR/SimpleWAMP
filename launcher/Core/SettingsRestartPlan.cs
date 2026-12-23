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
            bool phpChanged = previous.PhpBranch != choice.PhpBranch;
            bool sqlModeChanged = previous.LegacySql != choice.LegacySql;
            // A running Apache reloads php.ini to pick up mysqli.default_port.
            bool apacheNeedsRefresh = rootChanged || mariaDbPortChanged;
            // Another PHP means other libraries in the Apache process, which only a new process can load.
            bool apacheNeedsStop = apachePortChanged || phpChanged;
            bool reload = apacheHasProcesses && apacheNeedsRefresh && !apacheNeedsStop && apacheCanReload;
            bool stop = apacheHasProcesses && (apacheNeedsStop || (apacheNeedsRefresh && !apacheCanReload));
            return new SettingsRestartPlan(stop, reload, mariaDbHasProcesses && (mariaDbPortChanged || sqlModeChanged));
        }
    }
}
