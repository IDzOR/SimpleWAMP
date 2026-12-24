using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SimpleWamp.App.Ui
{
    // Owner-drawn CheckBox rendering a full clickable V2 toggle row (label left, 32x18 switch right).
    // Inherits CheckBox so Win32 BM_CLICK, Spacebar toggle, Tab navigation and accessibility work natively.
    internal sealed class ToggleSwitch : CheckBox
    {
        private UiTheme theme;
        private double scale = 1.0;
        private bool hovered;
        private Font font, noteFont;

        internal bool ShowTopDivider { get; set; }
        internal string Note { get; set; }

        internal ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            Appearance = Appearance.Normal;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        internal void ApplyStyle(UiTheme palette, double uiScale)
        {
            theme = palette;
            scale = uiScale;
            UiFonts.Replace(ref font, this, 12f, scale, FontStyle.Regular);
            if (Note != null) UiFonts.ReplaceOwned(ref noteFont, 11f, scale, FontStyle.Regular);
            Invalidate();
        }

        internal int MeasureMinWidth(double uiScale)
        {
            var activeFont = font ?? Font;
            int textW = UiOverflowCheck.MeasureWidth(Text, activeFont, noPadding: false);
            return DrawHelpers.Px(2, uiScale) + textW + DrawHelpers.Px(10, uiScale) + DrawHelpers.Px(32, uiScale) + DrawHelpers.Px(2, uiScale);
        }

        internal void CollectTextOverflows(System.Collections.Generic.List<string> overflows, string elementName)
        {
            var activeFont = font ?? Font;
            if (activeFont == null) return;
            int trackW = DrawHelpers.Px(32, scale);
            int trackX = Width - trackW - DrawHelpers.Px(2, scale);
            int textAvail = Math.Max(0, trackX - DrawHelpers.Px(10, scale));
            UiOverflowCheck.Check(overflows, elementName, Text, activeFont, textAvail, noPadding: Note != null);
            if (Note != null && noteFont != null) UiOverflowCheck.Check(overflows, elementName + ".Note", Note, noteFont, textAvail, noPadding: true);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            var g = pevent.Graphics;
            if (theme == null)
            {
                base.OnPaint(pevent);
                return;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var bg = hovered ? theme.Hover : theme.Card;
            using (var brush = new SolidBrush(bg))
                g.FillRectangle(brush, ClientRectangle);

            if (ShowTopDivider)
            {
                using (var pen = new Pen(theme.BorderSubtle, 1f))
                    g.DrawLine(pen, 0, 0, Width, 0);
            }

            int trackW = DrawHelpers.Px(32, scale);
            int trackH = DrawHelpers.Px(18, scale);
            int thumbD = DrawHelpers.Px(14, scale);
            int pad = DrawHelpers.Px(2, scale);
            int trackX = Width - trackW - DrawHelpers.Px(2, scale);
            int trackY = (Height - trackH) / 2;

            var textRect = new Rectangle(DrawHelpers.Px(2, scale), 0, Math.Max(0, trackX - DrawHelpers.Px(10, scale)), Height);
            if (Note != null && noteFont != null)
            {
                int half = Height / 2;
                TextRenderer.DrawText(g, Note, noteFont, new Rectangle(textRect.X, half, textRect.Width, Height - half), theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                textRect.Height = half;
            }
            TextRenderer.DrawText(g, Text, font ?? Font, textRect, Enabled ? theme.Text : theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                (Note == null ? TextFormatFlags.Default : TextFormatFlags.NoPadding));

            var trackRect = new RectangleF(trackX, trackY, trackW, trackH);
            DrawHelpers.FillRounded(g, trackRect, trackH / 2f, Checked ? theme.Accent : theme.TrackOff);

            int thumbX = Checked ? trackX + trackW - thumbD - pad : trackX + pad;
            int thumbY = trackY + (trackH - thumbD) / 2;
            using (var thumbBrush = new SolidBrush(Checked ? theme.ThumbOn : theme.ThumbOff))
                g.FillEllipse(thumbBrush, thumbX, thumbY, thumbD, thumbD);

            if (Focused && ShowFocusCues)
                DrawHelpers.DrawFocusRing(g, new Rectangle(1, 1, Math.Max(0, Width - 2), Math.Max(0, Height - 2)), DrawHelpers.Px(4, scale), theme.Accent, scale);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { UiFonts.DisposeOwned(ref font); UiFonts.DisposeOwned(ref noteFont); }
        }
    }
}
