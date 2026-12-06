using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // One status surface for every page, above the native bottom frame.
    internal sealed class StatusBar : Panel
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly StatusLine status;
        private readonly Timer timer = new Timer { Interval = 100 };
        private readonly ToolTip toolTip = new ToolTip();
        private UiTheme theme;
        private double scale;
        private Font font;
        private TrayState state;
        private string summary = string.Empty;

        internal StatusBar()
        {
            status = new StatusLine(() => clock.Elapsed);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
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
            UiFonts.ReplaceOwned(ref font, 11f, scale, FontStyle.Bold);
            Invalidate();
        }

        internal void UpdateSummary(TrayState next, int running, string detail, Localizer text)
        {
            string label;
            switch (next)
            {
                case TrayState.Running: label = text.Get("AllRunning"); break;
                case TrayState.Idle: label = text.Get("AllStopped"); break;
                case TrayState.Error:
                    label = string.IsNullOrWhiteSpace(detail) ? text.Get("ServersFailed") : text.Format("TrayErrorDetail", detail);
                    break;
                default: label = text.Format("SomeRunning", running); break;
            }
            if (state == next && summary == label) return;
            state = next;
            summary = label;
            AccessibleName = label;
            Invalidate();
        }

        internal void SetMessage(SettingsStatusKind kind, string message)
        {
            status.Show(kind, message);
            RefreshMessage();
        }

        internal void SetApplyMessage(SettingsStatusKind kind, string message, bool sameVisit)
        {
            if (status.ShowApply(kind, message, sameVisit)) RefreshMessage();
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
            AccessibleDescription = status.Message;
            toolTip.SetToolTip(this, status.Message);
            Invalidate();
        }

        private int Px(int logical) => DrawHelpers.Px(logical, scale);
        private int SummaryWidth => Math.Min(DrawHelpers.MeasurePillWidth(summary, font, scale), Math.Max(0, Width * 2 / 5));

        internal void CollectTextOverflows(List<string> overflows)
        {
            // Long process names/paths may be elided by design. Check localized short summaries.
            if (font == null || state == TrayState.Error) return;
            UiOverflowCheck.Check(overflows, "StatusBar.Summary", summary, font,
                DrawHelpers.PillTextAvailableWidth(SummaryWidth, scale), noPadding: true);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (theme == null || font == null) { base.OnPaintBackground(e); return; }
            var g = e.Graphics;
            using (var bg = new SolidBrush(theme.Bar)) g.FillRectangle(bg, ClientRectangle);
            using (var border = new Pen(theme.Border)) g.DrawLine(border, 0, 0, Width, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var tone = state == TrayState.Running ? theme.Green : state == TrayState.Error ? theme.Red :
                state == TrayState.Idle ? theme.Gray : theme.Amber;
            var fill = state == TrayState.Running ? theme.GreenBg : state == TrayState.Error ? theme.RedBg :
                state == TrayState.Idle ? theme.GrayBg : theme.AmberBg;
            int pillH = Px(20), pillW = SummaryWidth;
            var pill = new Rectangle(Px(12), (Height - pillH) / 2, pillW, pillH);
            DrawHelpers.DrawPill(g, pill, fill, tone, summary, font, scale);

            var kind = status.Kind;
            if (kind == SettingsStatusKind.None) return;
            int left = pill.Right + Px(10);
            Color color = kind == SettingsStatusKind.Invalid || kind == SettingsStatusKind.Error ? theme.Red :
                kind == SettingsStatusKind.Reverted ? theme.Amber : kind == SettingsStatusKind.Busy ? theme.Muted : theme.Green;
            var messageBounds = new Rectangle(left, 1, Math.Max(0, Width - Px(12) - left), Height - 1);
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
