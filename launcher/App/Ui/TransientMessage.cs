using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // Right-aligned transient status text at the bottom right of the content area on all pages.
    // Paints directly on the page background with no bar fill and no border.
    internal sealed class TransientMessage : Control
    {
        private readonly StatusLine status;
        private readonly Timer timer = new Timer { Interval = 100 };
        private readonly ToolTip toolTip = new ToolTip();
        private UiTheme theme;
        private double scale = 1.0;
        private Font font;
        private SettingsStatusKind displayedKind;

        internal TransientMessage() : this(StartClock()) { }

        internal TransientMessage(Func<TimeSpan> clock)
        {
            status = new StatusLine(clock);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = string.Empty;
            AccessibleDescription = string.Empty;
            timer.Tick += OnExpiryTick;
        }

        private static Func<TimeSpan> StartClock()
        {
            var clock = Stopwatch.StartNew();
            return () => clock.Elapsed;
        }

        private void OnExpiryTick(object sender, EventArgs e)
        {
            if (status.Kind != displayedKind) RefreshMessage();
        }

        internal void ApplyStyle(UiTheme palette, double uiScale)
        {
            if (ReferenceEquals(theme, palette) && scale == uiScale) return;
            theme = palette;
            scale = uiScale;
            BackColor = theme.Page;
            UiFonts.ReplaceOwned(ref font, 11f, scale, FontStyle.Bold);
            Invalidate();
        }

        internal void BeginClosing(string message)
        {
            if (!status.BeginClosing(message)) return;
            RefreshMessage();
            Update(); // Paint now, before cancellation and asynchronous service stops.
        }

        internal void SetMessage(SettingsStatusKind kind, string message, ServerKind? draftService = null)
        {
            status.Show(kind, message, draftService);
            RefreshMessage();
        }

        internal void BeginPortDraft(ServerKind service)
        {
            if (status.BeginPortDraft(service)) RefreshMessage();
        }

        internal void SetPortConflict(ServerKind service, string message)
        {
            status.ShowPortConflict(service, message);
            RefreshMessage();
        }

        internal void UpdateLivePortConflict(ServerKind service, string message, bool refresh = false)
        {
            if (status.UpdateLivePortConflict(service, message, refresh)) RefreshMessage();
        }

        internal void SetApplyMessage(SettingsStatusKind kind, string message, bool sameVisit, ServerKind? conflictOwner = null)
        {
            if (status.ShowApply(kind, message, sameVisit, conflictOwner)) RefreshMessage();
        }

        internal void OnServiceStateUpdated(ServerKind service, ServerStatus statusValue, bool hadConflict, bool hasConflict)
        {
            if (status.OnServiceStateUpdated(service, statusValue, hadConflict, hasConflict)) RefreshMessage();
        }

        internal void OnPortChangedOrReverted(ServerKind service)
        {
            if (status.OnPortChangedOrReverted(service)) RefreshMessage();
        }

        internal void PageChanged(bool leavingEditor)
        {
            status.PageChanged(leavingEditor);
            RefreshMessage();
        }

        internal void Corrected()
        {
            var before = status.Kind;
            status.Corrected();
            if (before != status.Kind) RefreshMessage();
        }

        private void RefreshMessage()
        {
            displayedKind = status.Kind;
            timer.Enabled = displayedKind != SettingsStatusKind.None && displayedKind != SettingsStatusKind.Invalid &&
                displayedKind != SettingsStatusKind.Busy && displayedKind != SettingsStatusKind.PortConflict;
            string message = status.Message;
            if (AccessibleName != message)
            {
                AccessibleName = message;
                AccessibleDescription = message;
                // The native HWND proxy also needs the caption for an owner-painted control.
                Text = message;
                toolTip.SetToolTip(this, message);
                if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
            }
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (theme == null || font == null) { base.OnPaintBackground(e); return; }
            var g = e.Graphics;
            using (var bg = new SolidBrush(theme.Page)) g.FillRectangle(bg, ClientRectangle);
            var kind = displayedKind;
            if (kind == SettingsStatusKind.None) return;
            Color color = kind == SettingsStatusKind.Invalid || kind == SettingsStatusKind.Error ? theme.Red :
                (kind == SettingsStatusKind.Reverted || kind == SettingsStatusKind.PortConflict) ? theme.Amber : kind == SettingsStatusKind.Busy ? theme.Muted : theme.Green;
            int padX = DrawHelpers.Px(UiLayout.PagePadXLogical, scale);
            var messageBounds = new Rectangle(padX, 0, Math.Max(0, Width - padX * 2), Height);
            TextRenderer.DrawText(g, Text, font, messageBounds, color,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); toolTip.Dispose(); UiFonts.DisposeOwned(ref font); }
            base.Dispose(disposing);
        }
    }
}
