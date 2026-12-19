using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class StatusLineTests
    {
        [Fact]
        public void LiveConflictIsOwnedAndReplacedDirectlyByApplyFailure()
        {
            var status = new StatusLine(() => TimeSpan.Zero);
            Assert.True(status.UpdateLivePortConflict(ServerKind.Apache, "live owner"));
            Assert.Equal(SettingsStatusKind.PortConflict, status.Kind);
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "live owner"));
            Assert.False(status.UpdateLivePortConflict(ServerKind.MariaDb, null));
            Assert.False(status.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, false, false));
            Assert.True(status.ShowApply(SettingsStatusKind.Invalid, "reject owner", sameVisit: true));
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, null));
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "stale probe"));
            Assert.Equal("reject owner", status.Message);
        }

        [Theory]
        [InlineData(SettingsStatusKind.Applied)]
        [InlineData(SettingsStatusKind.Valid)]
        [InlineData(SettingsStatusKind.Reverted)]
        public void ConfirmationWinsUntilExpiryThenRestoresTheStillBusyField(SettingsStatusKind confirmation)
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            line.UpdateLivePortConflict(ServerKind.Apache, "busy");
            line.Show(confirmation, "confirmation");
            Assert.False(line.UpdateLivePortConflict(ServerKind.Apache, "busy", refresh: true));
            now = TimeSpan.FromMilliseconds(3999);
            Assert.Equal(confirmation, line.Kind);
            Assert.Equal("confirmation", line.Message);
            now = TimeSpan.FromSeconds(4);
            Assert.Equal(SettingsStatusKind.PortConflict, line.Kind);
            Assert.Equal("busy", line.Message);
            Assert.Equal(ServerKind.Apache, line.ConflictService);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RevertSurvivesEitherPublicationOrderAndALateProbe(bool conflictArrivesBeforeRevert)
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            line.Show(SettingsStatusKind.Invalid, "invalid port");
            if (conflictArrivesBeforeRevert)
            {
                Assert.False(line.UpdateLivePortConflict(ServerKind.Apache, "saved port busy"));
                Assert.Equal(SettingsStatusKind.Invalid, line.Kind);
            }
            var edit = InvalidFieldEdit.Decide(true, "8080", "invalid port", saved => "Restored " + saved);
            line.Show(edit.Kind, edit.Message);
            if (!conflictArrivesBeforeRevert)
                Assert.False(line.UpdateLivePortConflict(ServerKind.Apache, "saved port busy"));
            Assert.Equal("Restored 8080", line.Message);

            now = TimeSpan.FromSeconds(2); // An already-running probe reports a different owner late.
            Assert.False(line.UpdateLivePortConflict(ServerKind.Apache, "updated port owner"));
            now = TimeSpan.FromMilliseconds(3999);
            Assert.False(line.UpdateLivePortConflict(ServerKind.Apache, "updated port owner", refresh: true));
            Assert.Equal((SettingsStatusKind.Reverted, "Restored 8080"), (line.Kind, line.Message));
            now = TimeSpan.FromSeconds(4);
            Assert.Equal((SettingsStatusKind.PortConflict, "updated port owner"), (line.Kind, line.Message));
            Assert.Equal(ServerKind.Apache, line.ConflictService);
        }

        [Fact]
        public void TypingAnotherPortClearsOnlyThatFieldsOldValidation()
        {
            var line = new StatusLine(() => TimeSpan.Zero);
            line.Show(SettingsStatusKind.Valid, "old Apache confirmation", ServerKind.Apache);
            Assert.False(line.BeginPortDraft(ServerKind.MariaDb));
            Assert.Equal("old Apache confirmation", line.Message);
            Assert.True(line.BeginPortDraft(ServerKind.Apache));
            Assert.Equal(SettingsStatusKind.None, line.Kind);
            Assert.True(line.UpdateLivePortConflict(ServerKind.Apache, "occupied"));
            Assert.Equal("occupied", line.Message);
            line.Show(SettingsStatusKind.Applied, "saved other change");
            Assert.False(line.BeginPortDraft(ServerKind.Apache));
            Assert.False(line.UpdateLivePortConflict(ServerKind.Apache, "another occupied port"));
            Assert.Equal("saved other change", line.Message);
        }

        [Fact]
        public void TypingAValidPortClearsOnlyThatFieldsRedInvalidMessage()
        {
            var line = new StatusLine(() => TimeSpan.Zero);
            line.Show(SettingsStatusKind.Invalid, "invalid Apache port", ServerKind.Apache);

            Assert.False(line.BeginPortDraft(ServerKind.MariaDb));
            Assert.Equal((SettingsStatusKind.Invalid, "invalid Apache port"), (line.Kind, line.Message));
            Assert.True(new PortFieldCandidate("8081", 8080, 3307).CanProbe);
            Assert.True(line.BeginPortDraft(ServerKind.Apache));
            Assert.Equal((SettingsStatusKind.None, string.Empty), (line.Kind, line.Message));
        }

        [Fact]
        public void ExplicitlyClearingAnObscuredConflictPreventsItFromReturning()
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            line.UpdateLivePortConflict(ServerKind.Apache, "old Apache conflict");
            line.Show(SettingsStatusKind.Applied, "confirmation");

            Assert.False(line.ClearPortConflict(ServerKind.Apache));
            Assert.Equal("confirmation", line.Message);
            now += TimeSpan.FromSeconds(4);
            Assert.Equal(SettingsStatusKind.None, line.Kind);
        }

        [Fact]
        public void RunningTransitionClearsStartErrorButPreservesSeparateLiveConflict()
        {
            var line = new StatusLine(() => TimeSpan.Zero);
            line.ShowPortConflict(ServerKind.Apache, "saved port start failed");
            Assert.False(line.UpdateLivePortConflict(ServerKind.Apache, "draft port still busy"));

            Assert.True(line.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, true, false));
            Assert.Equal((SettingsStatusKind.PortConflict, "draft port still busy"), (line.Kind, line.Message));
            Assert.Equal(ServerKind.Apache, line.ConflictService);
        }

        [Fact]
        public void RefreshCannotPromoteAnOlderConflictOverTheVisibleWarning()
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            Assert.True(line.UpdateLivePortConflict(ServerKind.Apache, "newer Apache conflict"));
            Assert.False(line.UpdateLivePortConflict(ServerKind.MariaDb, "older MariaDB conflict", refresh: true));
            line.Show(SettingsStatusKind.Applied, "confirmation");

            now += TimeSpan.FromSeconds(4);
            Assert.Equal("newer Apache conflict", line.Message);
            Assert.Equal(ServerKind.Apache, line.ConflictService);
        }

        [Fact]
        public void CorrectedDoesNotHideTheConflictShowingAfterAValidationExpires()
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            line.Show(SettingsStatusKind.Valid, "a different edit");
            line.UpdateLivePortConflict(ServerKind.Apache, "Apache conflict");
            now = TimeSpan.FromSeconds(4);
            Assert.Equal("Apache conflict", line.Message);
            line.Corrected();
            Assert.Equal((SettingsStatusKind.PortConflict, "Apache conflict"), (line.Kind, line.Message));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ClearingDisplayedConflictRevealsOtherServiceImmediately(bool afterExpiry)
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            line.UpdateLivePortConflict(ServerKind.Apache, "older Apache");
            line.UpdateLivePortConflict(ServerKind.MariaDb, "newer MariaDB");
            if (afterExpiry)
            {
                line.Show(SettingsStatusKind.Applied, "confirmation");
                now = TimeSpan.FromSeconds(4);
            }
            Assert.Equal("newer MariaDB", line.Message);
            Assert.True(line.UpdateLivePortConflict(ServerKind.MariaDb, null));
            Assert.Equal("older Apache", line.Message);
            Assert.Equal(ServerKind.Apache, line.ConflictService);
        }

        [Fact]
        public void ExplicitPortClearForgetsThatObservationAcrossLaterConfirmationExpiry()
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            line.UpdateLivePortConflict(ServerKind.MariaDb, "still busy");
            line.UpdateLivePortConflict(ServerKind.Apache, "old Apache conflict");
            Assert.True(line.ClearPortConflict(ServerKind.Apache));
            Assert.Equal("still busy", line.Message);
            line.Show(SettingsStatusKind.Applied, "confirmation");
            now = TimeSpan.FromSeconds(4);
            Assert.Equal("still busy", line.Message);
            line.Clear();
            Assert.Equal(SettingsStatusKind.None, line.Kind);
        }

        [Fact]
        public void ExpiryDoesNotRestoreAClearedFieldOrANonSettingsWarning()
        {
            var now = TimeSpan.Zero;
            var line = new StatusLine(() => now);
            line.Show(SettingsStatusKind.Reverted, "reverted");
            line.UpdateLivePortConflict(ServerKind.Apache, "busy");
            line.UpdateLivePortConflict(ServerKind.Apache, null);
            now = TimeSpan.FromSeconds(4);
            Assert.Equal(SettingsStatusKind.None, line.Kind);

            line.Show(SettingsStatusKind.Reverted, "reverted");
            line.UpdateLivePortConflict(ServerKind.Apache, "busy");
            line.PageChanged(leavingEditor: true);
            Assert.Equal("reverted", line.Message);
            now += TimeSpan.FromSeconds(4);
            Assert.Equal(SettingsStatusKind.None, line.Kind);
        }

        [Fact]
        public void ReprobeRestoresBusyMessageWithoutOverwritingANewerConflictOrError()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            Assert.True(status.UpdateLivePortConflict(ServerKind.Apache, "Apache still busy"));
            status.Show(SettingsStatusKind.Valid, "a different edit");
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "Apache still busy", refresh: true));
            now += TimeSpan.FromSeconds(4);
            Assert.Equal("Apache still busy", status.Message);
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "Apache still busy", refresh: true));

            Assert.True(status.UpdateLivePortConflict(ServerKind.MariaDb, "new database conflict"));
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "Apache still busy", refresh: true));
            Assert.Equal("new database conflict", status.Message);
            Assert.True(status.UpdateLivePortConflict(ServerKind.MariaDb, null));
            Assert.Equal("Apache still busy", status.Message);
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "Apache still busy", refresh: true));

            Assert.True(status.UpdateLivePortConflict(ServerKind.Apache, "new Apache conflict"));
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "Apache still busy", refresh: true));
            Assert.Equal("new Apache conflict", status.Message);
            Assert.True(status.ShowApply(SettingsStatusKind.Error, "explicit rejection", true, ServerKind.Apache));
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "Apache still busy", refresh: true));
            Assert.Equal("explicit rejection", status.Message);
            now += TimeSpan.FromSeconds(5);
            Assert.Equal("new Apache conflict", status.Message);
        }

        [Fact]
        public void StartingTheSavedListenerDoesNotClearTheTypedConflictBeforeItsProbe()
        {
            var line = new StatusLine(() => TimeSpan.Zero);
            line.UpdateLivePortConflict(ServerKind.Apache, "typed port occupied");
            Assert.False(line.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, true, false));
            Assert.Equal("typed port occupied", line.Message);
            Assert.True(line.UpdateLivePortConflict(ServerKind.Apache, null));
            Assert.Equal(SettingsStatusKind.None, line.Kind);
        }

        [Fact]
        public void EditingAndNavigationClearLiveConflictAndClosingIsFinal()
        {
            var status = new StatusLine(() => TimeSpan.Zero);
            Assert.True(status.UpdateLivePortConflict(ServerKind.Apache, "live"));
            Assert.True(status.OnPortChangedOrReverted(ServerKind.Apache));
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.True(status.UpdateLivePortConflict(ServerKind.Apache, "live"));
            status.PageChanged(leavingEditor: true);
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.True(status.BeginClosing("closing"));
            Assert.False(status.UpdateLivePortConflict(ServerKind.Apache, "late"));
        }

        [Fact]
        public void ClosingReplacesTheOldMessageAndCannotExpireOrBeOverwritten()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.ShowApply(SettingsStatusKind.Error, "previous failure", sameVisit: false, conflictOwner: ServerKind.Apache);

            Assert.True(status.BeginClosing("Closing…"));
            Assert.Equal(SettingsStatusKind.Busy, status.Kind);
            Assert.Equal("Closing…", status.Message);
            Assert.Null(status.ConflictService);
            now += TimeSpan.FromMinutes(1);
            Assert.Equal("Closing…", status.Message);

            Assert.False(status.BeginClosing("duplicate"));
            foreach (var other in new[] { SettingsStatusKind.Applied, SettingsStatusKind.Busy, SettingsStatusKind.Invalid, SettingsStatusKind.Error })
            {
                status.Show(other, "unrelated status");
                Assert.False(status.ShowApply(other, "late apply", sameVisit: true));
            }
            Assert.False(status.ShowApply(SettingsStatusKind.Error, "late global failure", sameVisit: false));
            status.ShowPortConflict(ServerKind.Apache, "late conflict");
            Assert.False(status.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, true, false));
            status.OnPortChangedOrReverted(ServerKind.Apache);
            status.Corrected();
            status.PageChanged(leavingEditor: true);
            status.PageChanged(leavingEditor: false);
            status.Clear();
            now += TimeSpan.FromMinutes(1);
            Assert.Equal(SettingsStatusKind.Busy, status.Kind);
            Assert.Equal("Closing…", status.Message);
            Assert.Null(status.ConflictService);
        }

        [Theory]
        [InlineData(true, true, false, true)]
        [InlineData(true, true, true, false)]
        [InlineData(true, false, false, false)]
        [InlineData(false, true, false, false)]
        [InlineData(false, false, true, false)]
        public void OnlyAnUnforcedUserCloseWithTrayEnabledHidesInsteadOfExiting(
            bool userClosing, bool closeToTray, bool forceExit, bool hides)
        {
            Assert.Equal(hides, LauncherSettings.ShouldHideOnClose(userClosing, closeToTray, forceExit));
        }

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
