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
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly StatusLine status;
        private readonly Timer timer = new Timer { Interval = 100 };
        private readonly ToolTip toolTip = new ToolTip();
        private UiTheme theme;
        private double scale = 1.0;
        private Font font;

        internal TransientMessage()
        {
            status = new StatusLine(() => clock.Elapsed);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            timer.Tick += (_, __) =>
            {
                if (status.Kind != SettingsStatusKind.None) return;
                RefreshMessage();
            };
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

        internal void SetMessage(SettingsStatusKind kind, string message)
        {
            status.Show(kind, message);
            RefreshMessage();
        }

        internal void SetPortConflict(ServerKind service, string message)
        {
            status.ShowPortConflict(service, message);
            RefreshMessage();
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
            var kind = status.Kind;
            timer.Enabled = kind != SettingsStatusKind.None && kind != SettingsStatusKind.Invalid && kind != SettingsStatusKind.Busy;
            AccessibleName = status.Message;
            AccessibleDescription = status.Message;
            toolTip.SetToolTip(this, status.Message);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (theme == null || font == null) { base.OnPaintBackground(e); return; }
            var g = e.Graphics;
            using (var bg = new SolidBrush(theme.Page)) g.FillRectangle(bg, ClientRectangle);
            var kind = status.Kind;
            if (kind == SettingsStatusKind.None) return;
            Color color = kind == SettingsStatusKind.Invalid || kind == SettingsStatusKind.Error ? theme.Red :
                kind == SettingsStatusKind.Reverted ? theme.Amber : kind == SettingsStatusKind.Busy ? theme.Muted : theme.Green;
            int padX = DrawHelpers.Px(UiLayout.PagePadXLogical, scale);
            var messageBounds = new Rectangle(padX, 0, Math.Max(0, Width - padX * 2), Height);
            TextRenderer.DrawText(g, status.Message, font, messageBounds, color,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); toolTip.Dispose(); UiFonts.DisposeOwned(ref font); }
            base.Dispose(disposing);
        }
    }
}
