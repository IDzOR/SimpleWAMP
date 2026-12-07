using System;

namespace SimpleWamp.Core
{
    public enum SettingsStatusKind { None, Applied, Valid, Invalid, Error, Busy, Reverted }

    public sealed class StatusLine
    {
        private readonly Func<TimeSpan> clock;
        private TimeSpan? expires;
        private bool globalApplyError;
        private SettingsStatusKind kind;
        private string message = string.Empty;
        private ServerKind? conflictService;

        public StatusLine(Func<TimeSpan> clock) => this.clock = clock;

        public SettingsStatusKind Kind => expires.HasValue && clock() >= expires.Value ? SettingsStatusKind.None : kind;
        public string Message => Kind == SettingsStatusKind.None ? string.Empty : message;
        public ServerKind? ConflictService => Kind == SettingsStatusKind.None ? (ServerKind?)null : conflictService;

        public void Show(SettingsStatusKind next, string text) => ShowInternal(next, text, conflictOwner: null);

        public void ShowPortConflict(ServerKind service, string text) => ShowInternal(SettingsStatusKind.Error, text, service);

        private void ShowInternal(SettingsStatusKind next, string text, ServerKind? conflictOwner)
        {
            kind = next;
            globalApplyError = false;
            conflictService = next == SettingsStatusKind.None ? (ServerKind?)null : conflictOwner;
            message = text ?? string.Empty;
            expires = next == SettingsStatusKind.None || next == SettingsStatusKind.Invalid || next == SettingsStatusKind.Busy
                ? (TimeSpan?)null : clock() + TimeSpan.FromSeconds(4);
        }

        // Apply is asynchronous: only failures are relevant outside the visit that initiated it.
        public bool ShowApply(SettingsStatusKind next, string text, bool sameVisit, ServerKind? conflictOwner = null)
        {
            if (!sameVisit && next != SettingsStatusKind.Error) return false;
            ShowInternal(next, text, conflictOwner);
            if (!sameVisit)
            {
                globalApplyError = true;
                expires = clock() + TimeSpan.FromSeconds(6);
            }
            return true;
        }

        // Clears an active port-conflict message owned by the given service.
        // Unrelated services and non-conflict persistent/transient errors remain untouched.
        public bool ClearPortConflict(ServerKind service)
        {
            if (Kind == SettingsStatusKind.None || conflictService != service) return false;
            Clear();
            return true;
        }

        public bool OnServiceStateUpdated(ServerKind service, ServerStatus status, bool hadConflict, bool hasConflict)
        {
            if (status == ServerStatus.Running || (hadConflict && !hasConflict))
                return ClearPortConflict(service);
            return false;
        }

        public bool OnPortChangedOrReverted(ServerKind service) => ClearPortConflict(service);

        public void Corrected()
        {
            if (kind == SettingsStatusKind.Invalid || kind == SettingsStatusKind.Valid) Clear();
        }

        public void PageChanged(bool leavingEditor)
        {
            // A navigation click can cause blur before its Click handler selects the new page.
            // Carry a blur warning onto the destination page, and keep a late apply failure global.
            if (globalApplyError && Kind == SettingsStatusKind.Error) return;
            if (!(leavingEditor && Kind == SettingsStatusKind.Reverted)) Clear();
        }

        public void Clear() => ShowInternal(SettingsStatusKind.None, string.Empty, conflictOwner: null);
    }
}
