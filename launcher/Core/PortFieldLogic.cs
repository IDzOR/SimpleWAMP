using System;
using System.Globalization;

namespace SimpleWamp.Core
{
    public enum PortEditAction { None, Confirm, Revert, Invalid, RevertInvalid }
    public enum PortEditExit { OtherControl, OwnControl, WindowDeactivated, EditorDismissed }

    public enum PortProbeState { Pending, Unknown, Free, Occupied }

    public readonly struct PortProbeResult
    {
        public PortProbeResult(PortProbeState state, int? pid = null, string executable = null, bool owned = false)
        {
            State = state;
            Pid = pid;
            Executable = executable;
            Owned = owned;
        }

        public PortProbeState State { get; }
        public int? Pid { get; }
        public string Executable { get; }
        public bool Owned { get; }
    }

    public readonly struct PortFieldCandidate
    {
        public PortFieldCandidate(string raw, int savedPort, int otherPort)
        {
            bool parsed = int.TryParse((raw ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port);
            Port = port;
            InRange = parsed && port >= 1 && port <= 65535;
            CanProbe = InRange && port != otherPort;
            IsSaved = port == savedPort;
        }

        public int Port { get; }
        public bool InRange { get; }
        public bool CanProbe { get; }
        public bool IsSaved { get; }

        public bool CanConfirm => CanProbe && !IsSaved;

        // The probe controls feedback, never eligibility to save a valid draft.
        public PortEditAction ConfirmDraft() => !CanProbe ? PortEditAction.Invalid
            : CanConfirm ? PortEditAction.Confirm : PortEditAction.None;

        public PortEditAction LeaveDraft(PortEditExit exit) => exit == PortEditExit.WindowDeactivated ? PortEditAction.None
            : !CanProbe ? PortEditAction.RevertInvalid
            : CanConfirm && exit != PortEditExit.OwnControl ? PortEditAction.Revert : PortEditAction.None;

        public bool ShouldConfirmDraft(PortProbeState probe, FieldState state, bool awaitingFirstResult) =>
            awaitingFirstResult && !IsSaved && state == FieldState.Valid &&
            (probe == PortProbeState.Free || probe == PortProbeState.Unknown);

        public (FieldState State, string Message) Decide(ServerStatus status, PortProbeResult probe, string overviewConflict, Localizer text) =>
            Decide(status, probe, overviewConflict, (port, executable, pid) => new PortConflictDetails(port, pid, executable).ShortText(text));

        public (FieldState State, string Message) Decide(ServerStatus status, PortProbeResult probe, string overviewConflict,
            Func<int, string, int?, string> conflictText)
        {
            if (!CanProbe) return (FieldState.Invalid, null);
            bool active = status == ServerStatus.Running || status == ServerStatus.Unresponsive ||
                status == ServerStatus.Starting || status == ServerStatus.Restarting || status == ServerStatus.Stopping;
            if (probe.Pid.HasValue && probe.Owned)
                return (IsSaved ? FieldState.Normal : FieldState.Valid, null);
            // An Overview conflict applies only to the same saved port and survives a probe error.
            if (IsSaved && !string.IsNullOrEmpty(overviewConflict))
                return (FieldState.Busy, null);
            if (!probe.Pid.HasValue && IsSaved && active) return (FieldState.Normal, null);
            if (probe.State == PortProbeState.Occupied)
                return (FieldState.Busy, IsSaved ? null : conflictText(Port, probe.Executable, probe.Pid));
            return (IsSaved || probe.State == PortProbeState.Pending ? FieldState.Normal : FieldState.Valid, null);
        }
    }

    public static class PortFieldLogic
    {
        public static bool IsCurrent(long sequence, string text, long currentSequence, string currentText) =>
            sequence == currentSequence && string.Equals(text, currentText, StringComparison.Ordinal);

        public static int NextDelay(bool visible, bool eligible, bool edited, FieldState state) =>
            !visible || !eligible ? 0 : edited ? 300 : state == FieldState.Busy ? 2000 : 0;
    }
}
