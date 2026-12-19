using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class SettingsApplierTests
    {
        private const string Pkg = @"C:\SimpleWAMP";

        private sealed class FakeRuntime : ISettingsRuntime
        {
            public bool ApacheHasProcesses { get; set; } = true;
            public bool MariaDbHasProcesses { get; set; } = true;
            public bool ApacheCanReload { get; set; } = true;
            public List<string> Trace { get; } = new List<string>();
            public Exception FailStopApache { get; set; }
            public Exception FailStopDb { get; set; }
            public Exception FailSave { get; set; }
            public Exception FailStartApache { get; set; }
            public Exception FailReloadApache { get; set; }
            public Exception FailStartDb { get; set; }
            public string AnsiFallbackPath { get; set; }
            public LauncherSettings Committed { get; private set; }
            public bool CommittedLanguageChanged { get; private set; }
            public List<SettingsRestartNotice> Notices { get; } = new List<SettingsRestartNotice>();

            public Task StopApacheAsync(CancellationToken cancel)
            {
                Trace.Add("stop-apache");
                if (FailStopApache != null) throw FailStopApache;
                ApacheHasProcesses = false;
                return Task.CompletedTask;
            }

            public Task StartApacheAsync(CancellationToken cancel)
            {
                Trace.Add("start-apache");
                if (FailStartApache != null) throw FailStartApache;
                ApacheHasProcesses = true;
                return Task.CompletedTask;
            }

            public Task ReloadApacheAsync(CancellationToken cancel)
            {
                Trace.Add("reload-apache");
                if (FailReloadApache != null) throw FailReloadApache;
                return Task.CompletedTask;
            }

            public Task StopMariaDbAsync(CancellationToken cancel)
            {
                Trace.Add("stop-db");
                if (FailStopDb != null) throw FailStopDb;
                MariaDbHasProcesses = false;
                return Task.CompletedTask;
            }

            public Task StartMariaDbAsync(CancellationToken cancel)
            {
                Trace.Add("start-db");
                if (FailStartDb != null) throw FailStartDb;
                MariaDbHasProcesses = true;
                return Task.CompletedTask;
            }

            public void SaveConfiguration(LauncherSettings choice, Action<string> ansiFallback)
            {
                Trace.Add("save");
                if (FailSave != null) throw FailSave;
                if (AnsiFallbackPath != null) ansiFallback?.Invoke(AnsiFallbackPath);
            }

            public void CommitLiveSettings(LauncherSettings choice, bool languageChanged)
            {
                Trace.Add("commit");
                Committed = choice;
                CommittedLanguageChanged = languageChanged;
            }

            public void OnRestarting(SettingsRestartNotice notice) => Notices.Add(notice);
        }

        [Fact]
        public async Task UiOnlyChangeWritesConfigAndAppliesLiveWithoutAnyRestart()
        {
            var rt = new FakeRuntime { AnsiFallbackPath = "httpd.conf" };
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.Theme = "dark";
            next.Language = "cs";
            next.CloseToTray = false;
            next.MinimizeToTray = true;

            var outcome = await SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None);

            Assert.Equal(new[] { "save", "commit" }, rt.Trace);
            Assert.Empty(rt.Notices);
            Assert.True(outcome.LanguageChanged);
            Assert.Equal("httpd.conf", Assert.Single(outcome.AnsiFallbacks));
            Assert.False(outcome.Plan.AnyRestart);
            Assert.Equal("dark", rt.Committed.Theme);
        }

        [Fact]
        public async Task ApachePortChangeStopsSavesCommitsThenStartsApacheOnly()
        {
            var rt = new FakeRuntime();
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.ApachePort = 8181;

            var outcome = await SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None);

            Assert.Equal(new[] { "stop-apache", "save", "commit", "start-apache" }, rt.Trace);
            Assert.Equal(new[] { SettingsRestartNotice.Apache }, rt.Notices);
            Assert.True(outcome.Plan.StopApache);
            Assert.False(outcome.Plan.ReloadApache);
            Assert.False(outcome.Plan.RestartMariaDb);
        }

        [Fact]
        public async Task MariaDbPortChangeRestartsDbAndGracefullyReloadsApache()
        {
            var rt = new FakeRuntime();
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.MariaDbPort = 3399;

            var outcome = await SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None);

            Assert.Equal(new[] { "stop-db", "save", "commit", "reload-apache", "start-db" }, rt.Trace);
            Assert.Contains("reload-apache", rt.Trace);
            Assert.Contains("start-db", rt.Trace);
            Assert.DoesNotContain("stop-apache", rt.Trace);
            Assert.Equal(new[] { SettingsRestartNotice.Both }, rt.Notices);
            Assert.True(outcome.Plan.ReloadApache);
            Assert.True(outcome.Plan.RestartMariaDb);
            Assert.False(outcome.Plan.StopApache);
        }

        [Fact]
        public async Task MariaDbPortChangeStopsAndStartsBothWhenApacheCannotReload()
        {
            var rt = new FakeRuntime { ApacheCanReload = false };
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.MariaDbPort = 3399;

            var outcome = await SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None);

            Assert.Contains("stop-apache", rt.Trace);
            Assert.Contains("stop-db", rt.Trace);
            Assert.Contains("start-apache", rt.Trace);
            Assert.Contains("start-db", rt.Trace);
            Assert.DoesNotContain("reload-apache", rt.Trace);
            Assert.True(outcome.Plan.StopApache);
            Assert.True(outcome.Plan.RestartMariaDb);
        }

        [Fact]
        public async Task RootChangeReloadsApacheGracefullyWithoutTouchingMariaDb()
        {
            var rt = new FakeRuntime();
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.RootDirectory = "{path}/site";

            var outcome = await SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None);

            Assert.Equal(new[] { "save", "commit", "reload-apache" }, rt.Trace);
            Assert.Equal(new[] { SettingsRestartNotice.Apache }, rt.Notices);
            Assert.True(outcome.Plan.ReloadApache);
            Assert.False(outcome.Plan.RestartMariaDb);
        }

        [Fact]
        public async Task SaveFailureRollsBackStoppedServersAndDoesNotCommitLiveSettings()
        {
            var rt = new FakeRuntime { FailSave = new IOException("disk full") };
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.ApachePort = 8181;
            next.MariaDbPort = 3399;

            await Assert.ThrowsAsync<IOException>(() => SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None));

            Assert.Null(rt.Committed);
            Assert.True(rt.ApacheHasProcesses);
            Assert.True(rt.MariaDbHasProcesses);
            Assert.Contains("start-apache", rt.Trace);
            Assert.Contains("start-db", rt.Trace);
        }

        [Fact]
        public async Task StopFailureOnOneServerRollsBackTheOtherStoppedServer()
        {
            var rt = new FakeRuntime { FailStopDb = new InvalidOperationException("db stuck") };
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.ApachePort = 8181;
            next.MariaDbPort = 3399;

            await Assert.ThrowsAsync<InvalidOperationException>(() => SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None));

            Assert.Null(rt.Committed);
            Assert.True(rt.ApacheHasProcesses);
            Assert.Contains("start-apache", rt.Trace);
            Assert.DoesNotContain("save", rt.Trace);
        }

        [Fact]
        public async Task RootChangeWithoutReloadStopsSavesAndStartsApache()
        {
            var previous = new LauncherSettings();
            var choice = previous.Clone();
            choice.RootDirectory = "{path}/other";
            var rt = new FakeRuntime { ApacheCanReload = false };

            var result = await SettingsApplier.TryApplyAsync(Pkg, previous, choice, rt, CancellationToken.None);

            Assert.True(result.Succeeded, result.Failure?.Message);
            Assert.Equal(new[] { "stop-apache", "save", "commit", "start-apache" }, rt.Trace);
            Assert.Equal(SettingsRestartNotice.Apache, Assert.Single(rt.Notices));
            Assert.Equal(previous.ApachePort, rt.Committed.ApachePort);
        }

        [Fact]
        public async Task PreCancelledApplyDoesNotTouchServicesOrPublishRestartNotice()
        {
            var previous = new LauncherSettings();
            var choice = previous.Clone();
            choice.ApachePort = 8181;
            var rt = new FakeRuntime();
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SettingsApplier.TryApplyAsync(Pkg, previous, choice, rt, cancel.Token));

            Assert.Empty(rt.Trace);
            Assert.Empty(rt.Notices);
        }

        [Fact]
        public async Task BothRunningServicesCanSwapPortsAfterBothStop()
        {
            var previous = new LauncherSettings();
            var choice = previous.Clone();
            choice.ApachePort = previous.MariaDbPort;
            choice.MariaDbPort = previous.ApachePort;
            var rt = new FakeRuntime();
            var result = await SettingsApplier.TryApplyAsync(Pkg, previous, choice, rt, CancellationToken.None);
            Assert.True(result.Succeeded);
            Assert.Equal(new[] { "stop-apache", "stop-db", "save", "commit", "start-apache", "start-db" }, rt.Trace);
        }

        [Fact]
        public async Task SaveFailureRestartsApacheWithItsPreviousSettings()
        {
            var previous = new LauncherSettings();
            var choice = previous.Clone();
            choice.ApachePort = 8181;
            var ioError = new IOException("disk full");
            var rt = new FakeRuntime { FailSave = ioError };

            var result = await SettingsApplier.TryApplyAsync(Pkg, previous, choice, rt, CancellationToken.None);

            Assert.False(result.Succeeded);
            Assert.False(result.Committed);
            Assert.Same(ioError, result.Failure);
            Assert.Null(rt.Committed);
            Assert.Equal(new[] { "stop-apache", "save", "start-apache" }, rt.Trace);
        }

        [Fact]
        public async Task CancelledOperationDoesNotRollBackDuringShutdown()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var rt = new FakeRuntime();
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.ApachePort = 8181;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SettingsApplier.ApplyAsync(Pkg, prev, next, rt, cts.Token));
            Assert.DoesNotContain("start-apache", rt.Trace);
            Assert.Null(rt.Committed);
        }

        [Theory]
        [InlineData(0, 3307)]
        [InlineData(65536, 3307)]
        [InlineData(70000, 3307)]
        [InlineData(3307, 3307)]
        [InlineData(8080, 0)]
        [InlineData(8080, 8080)]
        public async Task RejectsInvalidPortsBeforeTouchingRuntime(int apachePort, int dbPort)
        {
            var rt = new FakeRuntime();
            var prev = new LauncherSettings();
            var next = new LauncherSettings { ApachePort = apachePort, MariaDbPort = dbPort };

            await Assert.ThrowsAsync<InvalidOperationException>(() => SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None));
            Assert.Empty(rt.Trace);
        }

        [Theory]
        [InlineData(ServerKind.Apache)]
        [InlineData(ServerKind.MariaDb)]
        public async Task OccupiedDestinationStillCommitsAndStopsChangedService(ServerKind busy)
        {
            var previous = new LauncherSettings();
            var choice = previous.Clone();
            bool apache = busy == ServerKind.Apache;
            if (apache) choice.ApachePort = 8181;
            else choice.MariaDbPort = 3399;
            var failure = new InvalidOperationException("Port is used by busy.exe (PID 4242)");
            var rt = new FakeRuntime { FailStartApache = apache ? failure : null, FailStartDb = apache ? null : failure };
            var result = await SettingsApplier.TryApplyAsync(Pkg, previous, choice, rt, CancellationToken.None);
            Assert.False(result.Succeeded);
            Assert.True(result.Committed);
            Assert.Same(failure, result.Failure);
            Assert.Same(choice, rt.Committed);
            Assert.Equal(!apache, rt.ApacheHasProcesses);
            Assert.Equal(apache, rt.MariaDbHasProcesses);
            string name = apache ? "apache" : "db";
            Assert.Equal(apache ? new[] { "stop-" + name, "save", "commit", "start-" + name }
                : new[] { "stop-db", "save", "commit", "reload-apache", "start-db" }, rt.Trace);
        }

        [Fact]
        public async Task ChangingPortsOfStoppedServicesSavesWithoutStartingEither()
        {
            var previous = new LauncherSettings();
            var choice = previous.Clone();
            choice.ApachePort = 8181;
            choice.MariaDbPort = 3399;
            var rt = new FakeRuntime { ApacheHasProcesses = false, MariaDbHasProcesses = false };

            var result = await SettingsApplier.TryApplyAsync(Pkg, previous, choice, rt, CancellationToken.None);

            Assert.True(result.Succeeded);
            Assert.Equal(new[] { "save", "commit" }, rt.Trace);
        }

        [Fact]
        public async Task StartPortConflictPropagatesFailureAndNeverReportsApplied()
        {
            var conflict = new InvalidOperationException("Port 8181 is used by busy.exe (PID 4242)");
            var rt = new FakeRuntime { FailStartApache = conflict };
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.ApachePort = 8181;

            var result = await SettingsApplier.TryApplyAsync(Pkg, prev, next, rt, CancellationToken.None);
            bool showedApplied = result.Succeeded;

            Assert.False(result.Succeeded);
            Assert.False(showedApplied);
            Assert.True(result.Committed); // INI keeps new port while conflict card offers Change port
            Assert.Same(conflict, result.Failure);
            Assert.Equal(8181, rt.Committed.ApachePort);
            Assert.Equal(new[] { "stop-apache", "save", "commit", "start-apache" }, rt.Trace);
        }

        [Fact]
        public async Task ApacheExitDuringRestartFailsApplyAndNeverReportsApplied()
        {
            var exited = new InvalidOperationException("Apache exited before becoming ready (exit code 1). Check its logs.");
            var rt = new FakeRuntime { FailStartApache = exited };
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.ApachePort = 8182;

            await Assert.ThrowsAsync<InvalidOperationException>(() => SettingsApplier.ApplyAsync(Pkg, prev, next, rt, CancellationToken.None));
            var rt2 = new FakeRuntime { FailStartApache = exited };
            var result = await SettingsApplier.TryApplyAsync(Pkg, prev, next, rt2, CancellationToken.None);
            Assert.False(result.Succeeded);
            Assert.Same(exited, result.Failure);
            Assert.True(result.Committed);
        }

        [Fact]
        public async Task MariaDbStartConflictAndApacheReloadFailureBothFailTryApply()
        {
            var dbConflict = new InvalidOperationException("Port 3399 is used by other.exe (PID 99)");
            var rtDb = new FakeRuntime { FailStartDb = dbConflict };
            var prev = new LauncherSettings();
            var nextDb = prev.Clone();
            nextDb.MariaDbPort = 3399;
            var dbResult = await SettingsApplier.TryApplyAsync(Pkg, prev, nextDb, rtDb, CancellationToken.None);
            Assert.False(dbResult.Succeeded);
            Assert.Same(dbConflict, dbResult.Failure);

            var reloadErr = new InvalidOperationException("Could not restart Apache. Check its logs.");
            var rtReload = new FakeRuntime { FailReloadApache = reloadErr };
            var nextRoot = prev.Clone();
            nextRoot.RootDirectory = "{path}/site";
            var reloadResult = await SettingsApplier.TryApplyAsync(Pkg, prev, nextRoot, rtReload, CancellationToken.None);
            Assert.False(reloadResult.Succeeded);
            Assert.Same(reloadErr, reloadResult.Failure);
        }

        [Fact]
        public async Task TryApplyReportsCommittedFalseWhenSaveFailsAndSucceededTrueOnRealSuccess()
        {
            var rtFail = new FakeRuntime { FailSave = new IOException("readonly") };
            var prev = new LauncherSettings();
            var next = prev.Clone();
            next.ApachePort = 8183;
            var failed = await SettingsApplier.TryApplyAsync(Pkg, prev, next, rtFail, CancellationToken.None);
            Assert.False(failed.Succeeded);
            Assert.False(failed.Committed);
            Assert.IsType<IOException>(failed.Failure);

            var rtOk = new FakeRuntime();
            var ok = await SettingsApplier.TryApplyAsync(Pkg, prev, next, rtOk, CancellationToken.None);
            Assert.True(ok.Succeeded);
            Assert.True(ok.Committed);
            Assert.Null(ok.Failure);
            Assert.NotNull(ok.Outcome);
        }
    }
}
