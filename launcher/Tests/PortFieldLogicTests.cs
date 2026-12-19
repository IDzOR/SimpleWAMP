using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PortFieldLogicTests
    {
        [Theory]
        [InlineData("8081", PortEditAction.Revert)]
        [InlineData("invalid", PortEditAction.RevertInvalid)]
        [InlineData("8080", PortEditAction.None)]
        public void DeactivationKeepsTheDraftButDismissingSettingsReverts(string raw, PortEditAction dismissal)
        {
            var candidate = new PortFieldCandidate(raw, 8080, 3307);
            Assert.Equal(PortEditAction.None, candidate.LeaveDraft(PortEditExit.WindowDeactivated));
            Assert.Equal(dismissal, candidate.LeaveDraft(PortEditExit.EditorDismissed));
        }

        [Theory]
        [InlineData("8081", PortProbeState.Occupied, PortEditAction.Confirm, PortEditAction.Revert, PortEditAction.None)]
        [InlineData("8081", PortProbeState.Pending, PortEditAction.Confirm, PortEditAction.Revert, PortEditAction.None)]
        [InlineData("8080", PortProbeState.Occupied, PortEditAction.None, PortEditAction.None, PortEditAction.None)]
        [InlineData("3307", PortProbeState.Occupied, PortEditAction.Invalid, PortEditAction.RevertInvalid, PortEditAction.RevertInvalid)]
        [InlineData("65536", PortProbeState.Unknown, PortEditAction.Invalid, PortEditAction.RevertInvalid, PortEditAction.RevertInvalid)]
        public void DraftTransitionsSeparateConfirmFromLeaving(string raw, PortProbeState probe,
            PortEditAction confirm, PortEditAction leave, PortEditAction ownButton)
        {
            var candidate = new PortFieldCandidate(raw, 8080, 3307);
            var observation = candidate.Decide(ServerStatus.Stopped, new PortProbeResult(probe), null, (_, __, ___) => "occupied");
            Assert.Equal(confirm == PortEditAction.Confirm, candidate.CanConfirm);
            if (candidate.CanConfirm && probe == PortProbeState.Occupied) Assert.Equal(FieldState.Busy, observation.State);
            Assert.Equal(confirm, candidate.ConfirmDraft());
            Assert.Equal(leave, candidate.LeaveDraft(PortEditExit.OtherControl));
            Assert.Equal(ownButton, candidate.LeaveDraft(PortEditExit.OwnControl));
        }

        [Theory]
        [InlineData("0", false, false, false, PortProbeState.Occupied, null, FieldState.Invalid, null)]
        [InlineData("3307", false, false, false, PortProbeState.Occupied, null, FieldState.Invalid, null)]
        [InlineData("8080", true, true, true, PortProbeState.Occupied, "overview", FieldState.Normal, null)]
        [InlineData("8080", true, false, false, PortProbeState.Occupied, null, FieldState.Normal, null)]
        [InlineData("8080", true, true, false, PortProbeState.Occupied, null, FieldState.Busy, null)]
        [InlineData("8080", false, false, false, PortProbeState.Pending, "overview", FieldState.Busy, null)]
        [InlineData("8080", false, false, false, PortProbeState.Free, "overview", FieldState.Busy, null)]
        [InlineData("8080", false, false, false, PortProbeState.Unknown, "overview", FieldState.Busy, null)]
        [InlineData("8080", true, false, false, PortProbeState.Unknown, "overview", FieldState.Busy, null)]
        [InlineData("8081", false, false, false, PortProbeState.Unknown, "overview", FieldState.Valid, null)]
        [InlineData("8081", true, true, true, PortProbeState.Occupied, null, FieldState.Valid, null)]
        [InlineData("8081", false, true, false, PortProbeState.Occupied, null, FieldState.Busy, "8081:server.exe:42")]
        [InlineData("8081", false, false, false, PortProbeState.Free, "saved port only", FieldState.Valid, null)]
        [InlineData("8081", false, false, false, PortProbeState.Unknown, null, FieldState.Valid, null)]
        public void DecisionHonorsValidationAndActualOwnership(string raw, bool active, bool hasPid, bool owned,
            PortProbeState probe, string overview, FieldState expected, string message)
        {
            var candidate = new PortFieldCandidate(raw, 8080, 3307);
            var result = candidate.Decide(active ? ServerStatus.Running : ServerStatus.Stopped, new PortProbeResult(probe, hasPid ? 42 : (int?)null, "server.exe", owned),
                overview, (port, executable, pid) => $"{port}:{executable}:{pid ?? 42}");
            Assert.Equal(expected, result.State);
            Assert.Equal(message, result.Message);
            Assert.Equal(expected != FieldState.Invalid, candidate.CanProbe);
        }

        [Theory]
        [InlineData(ServerStatus.Starting)]
        [InlineData(ServerStatus.Restarting)]
        [InlineData(ServerStatus.Stopping)]
        [InlineData(ServerStatus.Unresponsive)]
        [InlineData(ServerStatus.Running)]
        public void ActiveServiceWithNoPidTreatsOnlyItsSavedPortAsOwned(ServerStatus status)
        {
            var candidate = new PortFieldCandidate("8080", 8080, 3307);
            string Describe(int port, string executable, int? pid) => "occupied";
            Assert.Equal(FieldState.Normal, candidate.Decide(status, new PortProbeResult(PortProbeState.Occupied, 42, owned: true), null, Describe).State);
            Assert.Equal(FieldState.Normal, candidate.Decide(status, new PortProbeResult(PortProbeState.Occupied), null, Describe).State);
            var otherPort = new PortFieldCandidate("8081", 8080, 3307);
            Assert.Equal(FieldState.Busy, otherPort.Decide(status, new PortProbeResult(PortProbeState.Occupied), null, Describe).State);
        }

        [Theory]
        [InlineData(ServerStatus.Unresponsive)]
        [InlineData(ServerStatus.Stopping)]
        [InlineData(ServerStatus.Stopped)]
        public void KnownListenerPidDeterminesOwnershipDespiteServiceStatus(ServerStatus status)
        {
            var candidate = new PortFieldCandidate("8080", 8080, 3307);
            string Describe(int port, string executable, int? pid) => "occupied";
            Assert.Equal(FieldState.Normal, candidate.Decide(status, new PortProbeResult(PortProbeState.Occupied, 42, owned: true), null, Describe).State);
            Assert.Equal(FieldState.Busy, candidate.Decide(status, new PortProbeResult(PortProbeState.Occupied, 42), null, Describe).State);
        }

        [Theory]
        [InlineData(PortProbeState.Pending, FieldState.Normal, false)]
        [InlineData(PortProbeState.Free, FieldState.Valid, true)]
        [InlineData(PortProbeState.Unknown, FieldState.Valid, true)]
        [InlineData(PortProbeState.Occupied, FieldState.Busy, false)]
        public void TypedPortOnlyConfirmsValidityAfterAFreeOrUnknownProbe(PortProbeState probe, FieldState state, bool confirms)
        {
            var candidate = new PortFieldCandidate("8081", 8080, 3307);
            var result = candidate.Decide(ServerStatus.Stopped, new PortProbeResult(probe), null, (_, __, ___) => "occupied");
            Assert.Equal(state, result.State);
            Assert.Equal(confirms, candidate.ShouldConfirmDraft(probe, result.State, awaitingFirstResult: true));
            Assert.False(candidate.ShouldConfirmDraft(probe, result.State, awaitingFirstResult: false));
            if (state == FieldState.Busy) Assert.Equal("occupied", result.Message);
        }

        [Theory]
        [InlineData(false, true, true, 0)]
        [InlineData(true, false, true, 0)]
        [InlineData(true, true, true, 300)]
        [InlineData(false, true, false, 0)]
        [InlineData(true, true, false, 2000)]
        public void TimerRules(bool visible, bool eligible, bool edited, int interval) =>
            Assert.Equal(interval, PortFieldLogic.NextDelay(visible, eligible, edited, FieldState.Busy));

        [Theory]
        [InlineData(FieldState.Normal)]
        [InlineData(FieldState.Valid)]
        [InlineData(FieldState.Invalid)]
        public void OnlyBusyFieldsRepeat(FieldState state) => Assert.Equal(0, PortFieldLogic.NextDelay(true, true, false, state));

        [Fact]
        public void DifferentSequenceOrTextDropsTheResultEvenIfAnEditWasReverted()
        {
            Assert.True(PortFieldLogic.IsCurrent(9, "8081", 9, "8081"));
            Assert.False(PortFieldLogic.IsCurrent(9, "8081", 10, "8081"));
            Assert.False(PortFieldLogic.IsCurrent(9, "8081", 9, "8082"));
        }
    }
}
