using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class StatusLineTests
    {
        [Fact]
        public void NewMessageRestartsTheFourSecondLifetime()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.Show(SettingsStatusKind.Valid, "valid");
            now += TimeSpan.FromSeconds(3);
            status.Show(SettingsStatusKind.Applied, "applied");
            now += TimeSpan.FromSeconds(3.9);
            Assert.Equal("applied", status.Message);
            now += TimeSpan.FromSeconds(0.1);
            Assert.Equal(SettingsStatusKind.None, status.Kind);
        }

        [Fact]
        public void InvalidTextOutlivesTimerAndClearsOnCorrectionOrPageChange()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.Show(SettingsStatusKind.Invalid, "invalid");
            now += TimeSpan.FromMinutes(1);
            Assert.Equal("invalid", status.Message);
            status.Corrected();
            Assert.Empty(status.Message);
            status.Show(SettingsStatusKind.Invalid, "invalid again");
            status.Clear();
            Assert.Empty(status.Message);
        }

        [Fact]
        public void InvalidEditUsesSavedValueOnlyOnExitAndThenExpires()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            var focused = InvalidFieldEdit.Decide(false, "{path}/site", "Invalid root", value => "Restored " + value);
            Assert.Null(focused.RestoredValue);
            status.Show(focused.Kind, focused.Message);
            now += TimeSpan.FromSeconds(10);
            Assert.Equal("Invalid root", status.Message);

            var left = InvalidFieldEdit.Decide(true, "{path}/site", "Invalid root", value => "Restored " + value);
            Assert.Equal("{path}/site", left.RestoredValue);
            status.Show(left.Kind, left.Message);
            status.PageChanged(leavingEditor: true);
            Assert.Equal(SettingsStatusKind.Reverted, status.Kind);
            Assert.Equal("Restored {path}/site", status.Message);
            now += TimeSpan.FromSeconds(4);
            Assert.Empty(status.Message);
        }

        [Fact]
        public void NavigationClearsOrdinaryAndPersistentMessages()
        {
            var status = new StatusLine(() => TimeSpan.Zero);
            status.Show(SettingsStatusKind.Applied, "applied");
            status.PageChanged(leavingEditor: true);
            Assert.Empty(status.Message);
            status.Show(SettingsStatusKind.Invalid, "invalid");
            status.PageChanged(leavingEditor: true);
            Assert.Empty(status.Message);
            status.Show(SettingsStatusKind.Reverted, "restored");
            status.PageChanged(leavingEditor: false);
            Assert.Empty(status.Message);
        }

        [Theory]
        [InlineData(SettingsStatusKind.Applied)]
        [InlineData(SettingsStatusKind.Busy)]
        public void ApplyNotificationFromPreviousVisitDoesNotReplaceCurrentStatus(SettingsStatusKind kind)
        {
            var status = new StatusLine(() => TimeSpan.Zero);
            status.Show(SettingsStatusKind.Valid, "current");
            status.ShowApply(kind, "late", sameVisit: false);
            Assert.Equal("current", status.Message);
        }

        [Fact]
        public void LateApplyFailureSurvivesForExactlySixSeconds()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.ShowApply(SettingsStatusKind.Error, "apply failed", sameVisit: false);
            now += TimeSpan.FromMilliseconds(5999);
            status.PageChanged(leavingEditor: false);
            Assert.Equal(SettingsStatusKind.Error, status.Kind);
            Assert.Equal("apply failed", status.Message);
            now += TimeSpan.FromMilliseconds(1);
            Assert.Empty(status.Message);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ApplyFailureWithRejectedFieldIsInvalidUntilCorrectedOrNavigation(bool navigate)
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.ShowApply(SettingsStatusKind.Invalid, "rejected port", sameVisit: true);
            now += TimeSpan.FromMinutes(1);
            Assert.Equal(SettingsStatusKind.Invalid, status.Kind);
            Assert.Equal("rejected port", status.Message);
            if (navigate) status.PageChanged(leavingEditor: true);
            else status.Corrected();
            Assert.Empty(status.Message);
        }

        [Fact]
        public void BusyStaysUntilReplacedAndPageChangeClearsImmediately()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.Show(SettingsStatusKind.Busy, "restarting");
            now += TimeSpan.FromMinutes(1);
            Assert.Equal("restarting", status.Message);
            status.Show(SettingsStatusKind.Applied, "applied");
            status.Clear();
            Assert.Empty(status.Message);
        }

        [Theory]
        [InlineData(ServerKind.Apache)]
        [InlineData(ServerKind.MariaDb)]
        public void PortConflictMessageClearsImmediatelyWhenThatServiceStartsRunning(ServerKind service)
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.ShowPortConflict(service, "Port 54400 is used by powershell.exe (PID 9452)");
            Assert.Equal(SettingsStatusKind.Error, status.Kind);
            Assert.Equal(service, status.ConflictService);
            Assert.NotEmpty(status.Message);

            // Unrelated service starting must NOT clear this service's conflict message.
            var other = service == ServerKind.Apache ? ServerKind.MariaDb : ServerKind.Apache;
            Assert.False(status.OnServiceStateUpdated(other, ServerStatus.Running, hadConflict: true, hasConflict: false));
            Assert.Equal(SettingsStatusKind.Error, status.Kind);
            Assert.Equal(service, status.ConflictService);

            // Conflicting service transitions to Running -> cleared immediately.
            now += TimeSpan.FromSeconds(1);
            Assert.True(status.OnServiceStateUpdated(service, ServerStatus.Running, hadConflict: true, hasConflict: false));
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.Empty(status.Message);
            Assert.Null(status.ConflictService);
        }

        [Fact]
        public void PortConflictMessageClearsWhenConflictCardDisappearsWhileStopped()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.ShowPortConflict(ServerKind.MariaDb, "Port 3307 is used by powershell.exe (PID 1234)");

            // Conflict still present -> message stays.
            Assert.False(status.OnServiceStateUpdated(ServerKind.MariaDb, ServerStatus.Stopped, hadConflict: true, hasConflict: true));
            Assert.Equal(SettingsStatusKind.Error, status.Kind);

            // Conflict card disappears (port freed externally) -> cleared immediately.
            Assert.True(status.OnServiceStateUpdated(ServerKind.MariaDb, ServerStatus.Stopped, hadConflict: true, hasConflict: false));
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.Empty(status.Message);
        }

        [Fact]
        public void PortConflictMessageClearsWhenPortFieldChangesOrRevertsOrPageSwitches()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);

            // Port field changed/reverted for owning service clears conflict, unrelated port does not.
            status.ShowPortConflict(ServerKind.Apache, "Port 8080 is used by other.exe (PID 11)");
            Assert.False(status.OnPortChangedOrReverted(ServerKind.MariaDb));
            Assert.Equal(SettingsStatusKind.Error, status.Kind);
            Assert.True(status.OnPortChangedOrReverted(ServerKind.Apache));
            Assert.Equal(SettingsStatusKind.None, status.Kind);

            // Page switch clears ordinary port-conflict message.
            status.ShowPortConflict(ServerKind.MariaDb, "Port 3307 is used by other.exe (PID 22)");
            status.PageChanged(leavingEditor: false);
            Assert.Equal(SettingsStatusKind.None, status.Kind);
        }

        [Fact]
        public void PersistentSettingsPortConflictClearsOnRunningConflictClearOrPortChangeButNotOtherService()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            Assert.True(status.ShowApply(SettingsStatusKind.Invalid, "Port 8085 is used by pwsh.exe (PID 5)", sameVisit: true, conflictOwner: ServerKind.Apache));
            now += TimeSpan.FromMinutes(1);
            Assert.Equal(SettingsStatusKind.Invalid, status.Kind);
            Assert.Equal(ServerKind.Apache, status.ConflictService);

            // MariaDB starting or clearing conflict does not clear Apache's persistent apply conflict.
            Assert.False(status.OnServiceStateUpdated(ServerKind.MariaDb, ServerStatus.Running, hadConflict: true, hasConflict: false));
            Assert.Equal(SettingsStatusKind.Invalid, status.Kind);

            // Apache reaching Running clears it.
            Assert.True(status.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, hadConflict: false, hasConflict: false));
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.Null(status.ConflictService);

            // Late global apply conflict survives page switch, but clears when owning service starts Running.
            Assert.True(status.ShowApply(SettingsStatusKind.Error, "Port 3308 is used by pwsh.exe (PID 9)", sameVisit: false, conflictOwner: ServerKind.MariaDb));
            status.PageChanged(leavingEditor: false);
            Assert.Equal(SettingsStatusKind.Error, status.Kind);
            Assert.True(status.OnServiceStateUpdated(ServerKind.MariaDb, ServerStatus.Running, hadConflict: true, hasConflict: false));
            Assert.Equal(SettingsStatusKind.None, status.Kind);
        }

        [Theory]
        [InlineData(SettingsStatusKind.Invalid, "Web root does not exist")]
        [InlineData(SettingsStatusKind.Error, "Cannot read or write package files")]
        [InlineData(SettingsStatusKind.Busy, "Restarting Apache...")]
        [InlineData(SettingsStatusKind.Reverted, "Invalid value - restored 8080")]
        public void UnrelatedPersistentOrTransientErrorsAreNotClearedWhenServicesStart(SettingsStatusKind kind, string text)
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.Show(kind, text);

            Assert.False(status.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, hadConflict: true, hasConflict: false));
            Assert.False(status.OnServiceStateUpdated(ServerKind.MariaDb, ServerStatus.Running, hadConflict: true, hasConflict: false));
            Assert.False(status.OnPortChangedOrReverted(ServerKind.Apache));
            Assert.False(status.OnPortChangedOrReverted(ServerKind.MariaDb));
            Assert.Equal(kind, status.Kind);
            Assert.Equal(text, status.Message);
        }

        [Fact]
        public void MainWindowAndLauncherViewWirePortConflictOwnershipAndClearHooks()
        {
            string repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string mainWindow = System.IO.File.ReadAllText(System.IO.Path.Combine(repoRoot, "launcher", "App", "MainWindow.cs"));
            string view = System.IO.File.ReadAllText(System.IO.Path.Combine(repoRoot, "launcher", "App", "LauncherView.cs"));
            Assert.Contains("view.SetPortConflictStatus(server.Kind, conflict.ShortMessage)", mainWindow, StringComparison.Ordinal);
            Assert.Contains("ExtractSingleConflictService(result.Failure)", mainWindow, StringComparison.Ordinal);
            Assert.Contains("transientMessage.OnServiceStateUpdated(", view, StringComparison.Ordinal);
            Assert.Contains("transientMessage.OnPortChangedOrReverted(", view, StringComparison.Ordinal);
        }
    }
}
