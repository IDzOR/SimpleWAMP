namespace SimpleWamp.Core
{
    public sealed class SettingsRestartPlan
    {
        public SettingsRestartPlan(bool apacheHasProcesses, bool mariaDbHasProcesses, bool apacheNeedsFullRestart)
        {
            StopApache = apacheHasProcesses && apacheNeedsFullRestart;
            ReloadApache = apacheHasProcesses && !apacheNeedsFullRestart;
            RestartMariaDb = mariaDbHasProcesses;
        }

        public bool StopApache { get; }
        public bool ReloadApache { get; }
        public bool RestartMariaDb { get; }
    }
}
