using System;
using System.Collections.Generic;

namespace SimpleWamp.Core
{
    public enum SettingsStatusKind { None, Applied, Valid, Invalid, Error, Busy, Reverted, PortConflict }

    public sealed class StatusLine
    {
        private readonly Func<TimeSpan> clock;
        private TimeSpan? expires;
        private bool globalApplyError;
        private bool closing;
        private SettingsStatusKind kind;
        private string message = string.Empty;
        private ServerKind? conflictService, draftFeedbackService;
        private readonly Dictionary<ServerKind, (string Text, long Order)> liveConflicts =
            new Dictionary<ServerKind, (string, long)>();
        private long liveOrder;

        public StatusLine(Func<TimeSpan> clock) => this.clock = clock;

        private bool PrimaryExpired => expires.HasValue && clock() >= expires.Value;

        private (SettingsStatusKind Kind, string Message, ServerKind? Owner) Current
        {
            get
            {
                if (kind != SettingsStatusKind.None && !PrimaryExpired) return (kind, message, conflictService);
                ServerKind? owner = null;
                string fallback = string.Empty;
                long latest = long.MinValue;
                foreach (var pair in liveConflicts)
                {
                    if (pair.Value.Order <= latest) continue;
                    latest = pair.Value.Order;
                    owner = pair.Key;
                    fallback = pair.Value.Text;
                }
                return (owner.HasValue ? SettingsStatusKind.PortConflict : SettingsStatusKind.None, fallback, owner);
            }
        }

        public SettingsStatusKind Kind => Current.Kind;
        public string Message => Current.Message;
        public ServerKind? ConflictService => Current.Owner;

        public void Show(SettingsStatusKind next, string text, ServerKind? draftService = null) =>
            ShowInternal(next, text, conflictOwner: null, draftService: draftService);

        public bool BeginPortDraft(ServerKind service)
        {
            // Obsolete validation for this exact edit must not cover the result of its replacement.
            if (draftFeedbackService != service || (Kind != SettingsStatusKind.Valid && Kind != SettingsStatusKind.Invalid)) return false;
            ResetPrimary();
            return true;
        }

        public void ShowPortConflict(ServerKind service, string text) => ShowInternal(SettingsStatusKind.Error, text, service);

        public bool UpdateLivePortConflict(ServerKind service, string text, bool refresh = false)
        {
            if (closing) return false;
            var before = Current;
            if (string.IsNullOrEmpty(text))
            {
                liveConflicts.Remove(service);
                if (before.Kind != SettingsStatusKind.PortConflict || before.Owner != service) return false;
                if (!PrimaryExpired && kind == SettingsStatusKind.PortConflict) ResetPrimary();
                return true;
            }
            if (!liveConflicts.TryGetValue(service, out var previous))
                liveConflicts[service] = (text, refresh && before.Kind == SettingsStatusKind.PortConflict ? 0 : ++liveOrder);
            else if (!refresh && previous.Text != text)
                liveConflicts[service] = (text, ++liveOrder);

            // Confirmations, operations and explicit errors retain their own lifetime.
            // Polling may not displace a newer live conflict, even for the same service.
            if (before.Kind != SettingsStatusKind.None && before.Kind != SettingsStatusKind.PortConflict) return false;
            if (before.Kind == SettingsStatusKind.PortConflict && (refresh || (before.Owner == service && before.Message == text))) return false;
            ShowInternal(SettingsStatusKind.PortConflict, text, service);
            return true;
        }

        // Shutdown is terminal for this window. Reuse Busy (no timeout and muted styling),
        // but do not let an in-flight operation or navigation replace or clear it.
        public bool BeginClosing(string text)
        {
            if (closing) return false;
            ShowInternal(SettingsStatusKind.Busy, text, conflictOwner: null);
            closing = true;
            return true;
        }

        private void ShowInternal(SettingsStatusKind next, string text, ServerKind? conflictOwner, ServerKind? draftService = null)
        {
            if (closing) return;
            kind = next;
            draftFeedbackService = draftService;
            globalApplyError = false;
            conflictService = next == SettingsStatusKind.None ? (ServerKind?)null : conflictOwner;
            message = text ?? string.Empty;
            expires = next == SettingsStatusKind.None || next == SettingsStatusKind.Invalid ||
                next == SettingsStatusKind.Busy || next == SettingsStatusKind.PortConflict
                ? (TimeSpan?)null : clock() + TimeSpan.FromSeconds(4);
        }

        // Apply is asynchronous: only failures are relevant outside the visit that initiated it.
        public bool ShowApply(SettingsStatusKind next, string text, bool sameVisit, ServerKind? conflictOwner = null)
        {
            if (closing || (!sameVisit && next != SettingsStatusKind.Error)) return false;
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
            if (closing) return false;
            var current = Current;
            liveConflicts.Remove(service);
            if (current.Kind == SettingsStatusKind.None || current.Owner != service) return false;
            ResetPrimary();
            return true;
        }

        public bool OnServiceStateUpdated(ServerKind service, ServerStatus status, bool hadConflict, bool hasConflict)
        {
            // The Settings candidate may be a different port, even when the saved listener runs.
            // Its probe handles that message separately.
            if (Kind == SettingsStatusKind.PortConflict || ConflictService != service ||
                (status != ServerStatus.Running && !(hadConflict && !hasConflict))) return false;
            ResetPrimary();
            return true;
        }

        public bool OnPortChangedOrReverted(ServerKind service) => ClearPortConflict(service);

        public void Corrected()
        {
            if (Kind == SettingsStatusKind.Invalid || Kind == SettingsStatusKind.Valid) ResetPrimary();
        }

        public void PageChanged(bool leavingEditor)
        {
            // A navigation click can cause blur before its Click handler selects the new page.
            // Carry a blur warning onto the destination page, and keep a late apply failure global.
            liveConflicts.Clear();
            if (globalApplyError && Kind == SettingsStatusKind.Error) return;
            if (!(leavingEditor && Kind == SettingsStatusKind.Reverted)) Clear();
        }

        private void ResetPrimary() => ShowInternal(SettingsStatusKind.None, string.Empty, conflictOwner: null);

        public void Clear()
        {
            if (closing) return;
            liveConflicts.Clear();
            ResetPrimary();
        }
    }
}
