using System;

namespace SimpleWamp.Core
{
    public readonly struct ServerCardHorizontalLayout
    {
        public int TextLeft { get; }
        public int TextWidth { get; }
        public int PillLeft { get; }
        public int PillWidth { get; }
        public int RestartLeft { get; }
        public int RestartWidth { get; }
        public int ActionLeft { get; }
        public int ActionWidth { get; }
        public bool RestartVisible { get; }
        public bool HasOverlap { get; }

        public ServerCardHorizontalLayout(int textLeft, int textWidth, int pillLeft, int pillWidth,
            int restartLeft, int restartWidth, int actionLeft, int actionWidth, bool restartVisible, bool hasOverlap)
        {
            TextLeft = textLeft;
            TextWidth = textWidth;
            PillLeft = pillLeft;
            PillWidth = pillWidth;
            RestartLeft = restartLeft;
            RestartWidth = restartWidth;
            ActionLeft = actionLeft;
            ActionWidth = actionWidth;
            RestartVisible = restartVisible;
            HasOverlap = hasOverlap;
        }
    }

    public enum RestartOrigin { Overview, SettingsApply }
    public enum RestartFailureKind { Generic, PortConflict }

    public readonly struct RestartTransientStatus
    {
        public bool ShowMessage { get; }
        public SettingsStatusKind Kind { get; }
        public string Message { get; }

        public RestartTransientStatus(bool showMessage, SettingsStatusKind kind, string message)
        {
            ShowMessage = showMessage;
            Kind = kind;
            Message = message ?? string.Empty;
        }
    }

    // Pure state-table, command-dispatch, and horizontal-alignment logic for Overview server cards.
    public static class ServerCardLogic
    {
        // Overview restarts report progress via card status pill, rail icon, and tray state (never the bottom-right strip).
        // Settings auto-apply restarts show the transient Busy message on the Settings page.
        public static RestartTransientStatus ResolveRestartTransientStatus(
            RestartOrigin origin, SettingsRestartNotice notice, Localizer text)
        {
            if (origin != RestartOrigin.SettingsApply || notice == SettingsRestartNotice.None || text == null)
                return new RestartTransientStatus(false, SettingsStatusKind.None, string.Empty);

            string message = notice == SettingsRestartNotice.Both ? text.Get("RestartingBoth")
                : notice == SettingsRestartNotice.Apache ? text.Format("RestartingService", "Apache")
                : notice == SettingsRestartNotice.MariaDb ? text.Format("RestartingService", "MariaDB")
                : string.Empty;

            return message.Length > 0
                ? new RestartTransientStatus(true, SettingsStatusKind.Busy, message)
                : new RestartTransientStatus(false, SettingsStatusKind.None, string.Empty);
        }

        // Restart failure status policy:
        // - Overview generic restart failures report only through the modal error dialog (no duplicate bottom-right message), matching Apache and MariaDB.
        // - Overview port conflicts are non-modal and surface in the bottom-right strip alongside the inline card.
        // - Settings auto-apply failures surface in the bottom-right strip.
        public static RestartTransientStatus ResolveRestartTransientStatus(
            RestartOrigin origin, RestartFailureKind failureKind, string errorMessage)
        {
            if (string.IsNullOrEmpty(errorMessage))
                return new RestartTransientStatus(false, SettingsStatusKind.None, string.Empty);

            if (origin == RestartOrigin.Overview)
            {
                return failureKind == RestartFailureKind.PortConflict
                    ? new RestartTransientStatus(true, SettingsStatusKind.Error, errorMessage)
                    : new RestartTransientStatus(false, SettingsStatusKind.None, string.Empty);
            }

            return new RestartTransientStatus(true, SettingsStatusKind.Error, errorMessage);
        }

        public static string ServiceName(ServerKind kind) => kind == ServerKind.Apache ? "Apache" : "MariaDB";

        public static string PrimaryCommand(ServerKind kind) => kind == ServerKind.Apache ? "ToggleApache" : "ToggleDb";

        public static string RestartCommand(ServerKind kind) => kind == ServerKind.Apache ? "RestartApache" : "RestartMariaDb";

        public static string RestartLabelKey(ServerKind kind) => kind == ServerKind.Apache ? "RestartApache" : "RestartMariaDb";

        public static bool CanShowRestartButton(bool supportsRestart, ServerStatus status, bool hasConflict)
        {
            return supportsRestart && !hasConflict && status == ServerStatus.Running;
        }

        public static bool CanEnableRestartButton(bool supportsRestart, ServerStatus status, bool hasConflict, bool controlsEnabled)
        {
            return controlsEnabled && CanShowRestartButton(supportsRestart, status, hasConflict);
        }

        public static ServerCardHorizontalLayout ComputeHorizontalLayout(
            int cardWidthPx, double scale, int actionWidthPx, int pillMeasuredWidthPx, bool restartVisible,
            int cardPadXLogical = UiLayout.CardPadXLogical, int bubbleLogical = 28, int restartSizeLogical = 26)
        {
            int padX = UiScale.Pixels(cardPadXLogical, scale);
            int bubSz = UiScale.Pixels(bubbleLogical, scale);
            int actionW = Math.Max(0, actionWidthPx);
            int actionX = Math.Max(padX, cardWidthPx - padX - actionW);

            int restartW = restartVisible ? UiScale.Pixels(restartSizeLogical, scale) : 0;
            int restartX = restartVisible ? Math.Max(padX, actionX - UiScale.Pixels(6, scale) - restartW) : actionX;

            int rightAnchor = (restartVisible ? restartX : actionX) - UiScale.Pixels(8, scale);
            int pillMeasured = Math.Max(0, pillMeasuredWidthPx);
            int minPillX = padX + bubSz + UiScale.Pixels(80, scale);
            int pillX = Math.Max(minPillX, rightAnchor - pillMeasured);
            int pillW = Math.Min(pillMeasured, Math.Max(0, rightAnchor - pillX));

            int textX = padX + bubSz + UiScale.Pixels(10, scale);
            int textW = Math.Max(0, pillX - textX - UiScale.Pixels(6, scale));

            bool overlap = textW < 20
                || textX + textW > pillX
                || pillW < pillMeasured
                || (restartVisible && (pillX + pillW > restartX || restartX + restartW > actionX))
                || (!restartVisible && pillX + pillW > actionX)
                || actionX + actionW > cardWidthPx;

            return new ServerCardHorizontalLayout(textX, textW, pillX, pillW, restartX, restartW, actionX, actionW, restartVisible, overlap);
        }
    }
}
