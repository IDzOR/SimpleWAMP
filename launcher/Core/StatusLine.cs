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

        public StatusLine(Func<TimeSpan> clock) => this.clock = clock;

        public SettingsStatusKind Kind => expires.HasValue && clock() >= expires.Value ? SettingsStatusKind.None : kind;
        public string Message => Kind == SettingsStatusKind.None ? string.Empty : message;

        public void Show(SettingsStatusKind next, string text)
        {
            kind = next;
            globalApplyError = false;
            message = text ?? string.Empty;
            expires = next == SettingsStatusKind.None || next == SettingsStatusKind.Invalid || next == SettingsStatusKind.Busy
                ? (TimeSpan?)null : clock() + TimeSpan.FromSeconds(4);
        }

        // Apply is asynchronous: only failures are relevant outside the visit that initiated it.
        public bool ShowApply(SettingsStatusKind next, string text, bool sameVisit)
        {
            if (!sameVisit && next != SettingsStatusKind.Error) return false;
            Show(next, text);
            if (!sameVisit)
            {
                globalApplyError = true;
                expires = clock() + TimeSpan.FromSeconds(6);
            }
            return true;
        }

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

        public void Clear() => Show(SettingsStatusKind.None, string.Empty);
    }
}
