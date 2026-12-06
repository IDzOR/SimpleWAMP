using System;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    // Five tray states share one three-bar silhouette. Idle uses the app palette; the other states use one color.
    public enum TrayState { Running, Partial, Error, Idle, Transition }

    public static class TrayStatus
    {
        public const string StateTemplateSlug = "run";
        public const string NoStateSlug = "none";
        public const int RunningBarRgb = 0x12A140;
        public const int PartialBarRgb = 0xC77A00;
        public const int ErrorBarRgb = 0xEF4444;
        public const int TransitionBarRgb = 0x1095D0;
        public const int MaxTooltipLength = 63;

        public static bool IsTransition(ServerStatus status) =>
            status == ServerStatus.Starting || status == ServerStatus.Stopping ||
            status == ServerStatus.Restarting;

        // Pure truth-table mapping from server statuses + failure flags (port conflict, failed start, unexpected exit).
        public static TrayState Map(ServerStatus apache, ServerStatus db, bool apacheFailed, bool dbFailed)
        {
            if (IsTransition(apache) || IsTransition(db)) return TrayState.Transition;
            if (apache == ServerStatus.Running && db == ServerStatus.Running) return TrayState.Running;
            if (apache == ServerStatus.Running || db == ServerStatus.Running ||
                apache == ServerStatus.Unresponsive || db == ServerStatus.Unresponsive) return TrayState.Partial;
            if (apacheFailed || dbFailed) return TrayState.Error;
            return TrayState.Idle;
        }

        public static int? BarColorRgb(TrayState state)
        {
            switch (state)
            {
                case TrayState.Running: return RunningBarRgb;
                case TrayState.Partial: return PartialBarRgb;
                case TrayState.Error: return ErrorBarRgb;
                case TrayState.Transition: return TransitionBarRgb;
                default: return null;
            }
        }

        // Picks the nearest pixel-grid SVG size (16/20/24/32) matching SystemInformation.SmallIconSize.
        public static int SelectGridSize(int requestedPx)
        {
            if (requestedPx <= 16) return 16;
            if (requestedPx <= 20) return 20;
            if (requestedPx <= 24) return 24;
            return 32;
        }

        public static string TemplateResourceName(TrayState state, int gridSize) =>
            state == TrayState.Idle ? NoStateResourceName(gridSize) : StateTemplateResourceName(gridSize);

        public static string StateTemplateResourceName(int gridSize) =>
            "SimpleWamp.Artwork.tray.tray3_" + StateTemplateSlug + "_" + SelectGridSize(gridSize) + ".svg";

        public static string NoStateResourceName(int gridSize) =>
            "SimpleWamp.Artwork.tray.tray3_" + NoStateSlug + "_" + SelectGridSize(gridSize) + ".svg";

        public static string FormatTooltip(TrayState state, Localizer text, string errorDetail = null)
        {
            string raw;
            if (state == TrayState.Error && !string.IsNullOrWhiteSpace(errorDetail))
            {
                var singleLine = errorDetail.Replace('\r', ' ').Replace('\n', ' ').Trim();
                raw = text.Format("TrayErrorDetail", singleLine);
                if (raw.Length > MaxTooltipLength)
                {
                    var owner = Regex.Match(singleLine, @"\(PID [0-9]{1,10}\)\z", RegexOptions.CultureInvariant);
                    if (owner.Success)
                    {
                        // A long process name may not fit even with the short template. Prefer the whole PID.
                        raw = text.Format("TrayErrorDetail", owner.Value);
                        if (raw.Length > MaxTooltipLength) return owner.Value;
                    }
                }
            }
            else
            {
                raw = text.Get("Tray" + state);
            }
            if (string.IsNullOrEmpty(raw)) return "SimpleWAMP";
            if (raw.Length <= MaxTooltipLength) return raw;
            return raw.Substring(0, MaxTooltipLength - 1) + "…";
        }
    }
}
