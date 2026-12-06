using System;

namespace SimpleWamp.Core
{
    // Visual state of each non-interactive service icon at the bottom of the left navigation rail.
    public enum RailIconState { Running, Stopped, Error, Warning, Transition }

    public static class RailStatus
    {
        public const int RunningRgb = 0x3CCB6A;
        public const int ErrorRgb = 0xEF4444;
        public const int WarningRgb = 0xF5A800;
        public const int TransitionRgb = 0x38BDF8;

        // Pure truth-table mapping from a single service's live status, pending conflict flag, and failure flag.
        public static RailIconState Map(ServerStatus status, bool hasConflict, bool hasFailure)
        {
            if (TrayStatus.IsTransition(status)) return RailIconState.Transition;
            if (status == ServerStatus.Running) return RailIconState.Running;
            if (status == ServerStatus.Unresponsive) return RailIconState.Warning;
            if (hasFailure) return RailIconState.Error;
            if (hasConflict) return RailIconState.Warning;
            return RailIconState.Stopped;
        }

        // Returns the fixed RGB color for active states, or null for Stopped (caller uses theme muted grey).
        public static int? ColorRgb(RailIconState state)
        {
            switch (state)
            {
                case RailIconState.Running: return RunningRgb;
                case RailIconState.Error: return ErrorRgb;
                case RailIconState.Warning: return WarningRgb;
                case RailIconState.Transition: return TransitionRgb;
                default: return null;
            }
        }

        public static string FormatAccessibleName(string serviceName, ServerStatus status, bool hasConflict, bool hasFailure, Localizer text)
        {
            string name = string.IsNullOrEmpty(serviceName) ? "Service" : serviceName;
            var state = Map(status, hasConflict, hasFailure);
            string label;
            if (text == null)
            {
                label = state.ToString();
            }
            else if (TrayStatus.IsTransition(status) || status == ServerStatus.Running || status == ServerStatus.Unresponsive)
            {
                label = text.Get(status.ToString());
            }
            else if (state == RailIconState.Error)
            {
                label = hasConflict ? text.Get("PortInUse") : text.Get("Stopped");
            }
            else if (state == RailIconState.Warning)
            {
                label = text.Get("PortInUse");
            }
            else
            {
                label = text.Get("Stopped");
            }
            return name + ": " + label;
        }
    }
}
