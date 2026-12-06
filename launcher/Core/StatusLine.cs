using System;

namespace SimpleWamp.Core
{
    public enum SettingsStatusKind { None, Applied, Valid, Invalid, Error, Busy, Reverted }

    public sealed class StatusLine
    {
        private readonly Func<TimeSpan> clock;
        private TimeSpan? expires;
        private SettingsStatusKind kind;
        private string message = string.Empty;

        public StatusLine(Func<TimeSpan> clock) => this.clock = clock;

        public SettingsStatusKind Kind => expires.HasValue && clock() >= expires.Value ? SettingsStatusKind.None : kind;
        public string Message => Kind == SettingsStatusKind.None ? string.Empty : message;

        public void Show(SettingsStatusKind next, string text)
        {
            kind = next;
            message = text ?? string.Empty;
            expires = next == SettingsStatusKind.None || next == SettingsStatusKind.Invalid || next == SettingsStatusKind.Busy
                ? (TimeSpan?)null : clock() + TimeSpan.FromSeconds(4);
        }

        public void Corrected()
        {
            if (kind == SettingsStatusKind.Invalid || kind == SettingsStatusKind.Valid) Clear();
        }

        public void PageChanged(bool leavingEditor)
        {
            // A navigation click can cause blur before its Click handler selects the new page.
            // Carry that timed warning onto the destination page; all other messages clear.
            if (!(leavingEditor && Kind == SettingsStatusKind.Reverted)) Clear();
        }

        public void Clear() => Show(SettingsStatusKind.None, string.Empty);
    }
}
