using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleWamp.Core
{
    public enum SettingsRestartNotice { None, Apache, MariaDb, Both }

    public interface ISettingsRuntime
    {
        bool ApacheHasProcesses { get; }
        bool MariaDbHasProcesses { get; }
        bool ApacheCanReload { get; }
        Task StopApacheAsync(CancellationToken cancel);
        Task StartApacheAsync(CancellationToken cancel);
        Task ReloadApacheAsync(CancellationToken cancel);
        Task StopMariaDbAsync(CancellationToken cancel);
        Task StartMariaDbAsync(CancellationToken cancel);
        void SaveConfiguration(LauncherSettings choice, Action<string> ansiFallback);
        void CommitLiveSettings(LauncherSettings choice, bool languageChanged);
        void OnRestarting(SettingsRestartNotice notice);
    }

    public sealed class SettingsApplyOutcome
    {
        public SettingsApplyOutcome(SettingsRestartPlan plan, IReadOnlyList<string> ansiFallbacks, bool languageChanged)
        {
            Plan = plan;
            AnsiFallbacks = ansiFallbacks;
            LanguageChanged = languageChanged;
        }

        public SettingsRestartPlan Plan { get; }
        public IReadOnlyList<string> AnsiFallbacks { get; }
        public bool LanguageChanged { get; }
    }

    public sealed class SettingsApplyResult
    {
        private SettingsApplyResult(SettingsApplyOutcome outcome, Exception failure, bool committed)
        {
            Outcome = outcome;
            Failure = failure;
            Committed = committed;
        }

        public bool Succeeded => Failure == null && Outcome != null;
        public SettingsApplyOutcome Outcome { get; }
        public Exception Failure { get; }
        public bool Committed { get; }

        public static SettingsApplyResult Success(SettingsApplyOutcome outcome) => new SettingsApplyResult(outcome, null, true);
        public static SettingsApplyResult Failed(Exception failure, bool committed) => new SettingsApplyResult(null, failure, committed);
    }

    // Orchestrates auto-apply in Core so every stop/save/rollback/restart branch is unit-tested with fakes.
    public static class SettingsApplier
    {
        // Returns a typed result so callers only show "Applied" when Succeeded is true.
        // Start/reload failures after save keep the committed INI and return Succeeded = false.
        public static async Task<SettingsApplyResult> TryApplyAsync(string folder, LauncherSettings previous, LauncherSettings choice,
            ISettingsRuntime runtime, CancellationToken cancel)
        {
            var tracker = new CommitTrackingRuntime(runtime);
            try
            {
                var outcome = await ApplyAsync(folder, previous, choice, tracker, cancel);
                return SettingsApplyResult.Success(outcome);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception e)
            {
                return SettingsApplyResult.Failed(e, tracker.Committed);
            }
        }

        private sealed class CommitTrackingRuntime : ISettingsRuntime
        {
            private readonly ISettingsRuntime inner;
            internal CommitTrackingRuntime(ISettingsRuntime inner) => this.inner = inner;
            internal bool Committed { get; private set; }
            public bool ApacheHasProcesses => inner.ApacheHasProcesses;
            public bool MariaDbHasProcesses => inner.MariaDbHasProcesses;
            public bool ApacheCanReload => inner.ApacheCanReload;
            public Task StopApacheAsync(CancellationToken cancel) => inner.StopApacheAsync(cancel);
            public Task StartApacheAsync(CancellationToken cancel) => inner.StartApacheAsync(cancel);
            public Task ReloadApacheAsync(CancellationToken cancel) => inner.ReloadApacheAsync(cancel);
            public Task StopMariaDbAsync(CancellationToken cancel) => inner.StopMariaDbAsync(cancel);
            public Task StartMariaDbAsync(CancellationToken cancel) => inner.StartMariaDbAsync(cancel);
            public void SaveConfiguration(LauncherSettings choice, Action<string> ansiFallback) => inner.SaveConfiguration(choice, ansiFallback);
            public void CommitLiveSettings(LauncherSettings choice, bool languageChanged)
            {
                inner.CommitLiveSettings(choice, languageChanged);
                Committed = true;
            }
            public void OnRestarting(SettingsRestartNotice notice) => inner.OnRestarting(notice);
        }

        public static async Task<SettingsApplyOutcome> ApplyAsync(string folder, LauncherSettings previous, LauncherSettings choice,
            ISettingsRuntime runtime, CancellationToken cancel)
        {
            if (previous == null) throw new ArgumentNullException(nameof(previous));
            if (choice == null) throw new ArgumentNullException(nameof(choice));
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));

            if (choice.ApachePort < 1 || choice.ApachePort > 65535 || choice.MariaDbPort < 1 || choice.MariaDbPort > 65535)
                throw new InvalidOperationException("PortRange");
            if (choice.ApachePort == choice.MariaDbPort)
                throw new InvalidOperationException("DistinctPorts");
            var rootCheck = WebRootValidator.Validate(folder, choice.RootDirectory, checkExists: false);
            if (!rootCheck.IsValid)
                throw new WebRootValidationException(rootCheck);

            var plan = SettingsRestartPlan.ForSave(folder, previous, choice,
                runtime.ApacheHasProcesses, runtime.MariaDbHasProcesses, runtime.ApacheCanReload);

            // Availability is checked by the server at start, after the new port is saved.
            cancel.ThrowIfCancellationRequested();

            bool apacheAffected = plan.StopApache || plan.ReloadApache;
            var notice = apacheAffected && plan.RestartMariaDb ? SettingsRestartNotice.Both
                : apacheAffected ? SettingsRestartNotice.Apache
                : plan.RestartMariaDb ? SettingsRestartNotice.MariaDb
                : SettingsRestartNotice.None;
            if (notice != SettingsRestartNotice.None) runtime.OnRestarting(notice);

            var fallbacks = new List<string>();
            try
            {
                await RunBothAsync(
                    () => plan.StopApache ? runtime.StopApacheAsync(cancel) : Task.CompletedTask,
                    () => plan.RestartMariaDb ? runtime.StopMariaDbAsync(cancel) : Task.CompletedTask,
                    cancel);
                cancel.ThrowIfCancellationRequested();
                runtime.SaveConfiguration(choice, fallbacks.Add);
            }
            catch
            {
                if (!cancel.IsCancellationRequested)
                {
                    try
                    {
                        await RunBothAsync(
                            () => plan.StopApache && !runtime.ApacheHasProcesses ? runtime.StartApacheAsync(cancel) : Task.CompletedTask,
                            () => plan.RestartMariaDb && !runtime.MariaDbHasProcesses ? runtime.StartMariaDbAsync(cancel) : Task.CompletedTask,
                            cancel);
                    }
                    catch { /* Preserve the original stop/save failure. */ }
                }
                throw;
            }

            bool languageChanged = !string.Equals(previous.Language, choice.Language, StringComparison.OrdinalIgnoreCase);
            runtime.CommitLiveSettings(choice, languageChanged);

            await RunBothAsync(
                () => plan.ReloadApache ? runtime.ReloadApacheAsync(cancel)
                    : plan.StopApache ? runtime.StartApacheAsync(cancel)
                    : Task.CompletedTask,
                () => plan.RestartMariaDb ? runtime.StartMariaDbAsync(cancel) : Task.CompletedTask,
                cancel);

            return new SettingsApplyOutcome(plan, fallbacks, languageChanged);
        }

        private static async Task RunBothAsync(Func<Task> one, Func<Task> two, CancellationToken cancel)
        {
            var errors = await Task.WhenAll(AttemptAsync(one, cancel), AttemptAsync(two, cancel));
            var messages = new List<Exception>();
            for (int i = 0; i < errors.Length; i++)
                if (errors[i] != null) messages.Add(errors[i]);
            if (messages.Count == 1) throw messages[0];
            if (messages.Count > 1) throw new AggregateException(messages);
        }

        private static async Task<Exception> AttemptAsync(Func<Task> action, CancellationToken cancel)
        {
            try
            {
                await action();
                return null;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return null; }
            catch (Exception e) { return e; }
        }
    }
}
