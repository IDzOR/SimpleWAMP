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
    }
}
