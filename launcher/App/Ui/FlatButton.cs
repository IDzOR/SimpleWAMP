using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SimpleWamp.App.Ui
{
    internal enum FlatButtonKind { Default, Primary, Outline, Tile, IconOnly }

    // Owner-drawn Button preserving native Win32 BUTTON HWND, keyboard focus, accessibility and BM_CLICK.
    internal sealed class FlatButton : Button
    {
        private UiTheme theme;
        private double scale = 1.0;
        private bool hovered, pressed;
        private Font font;
        private Color? backdrop;

        internal FlatButtonKind Kind { get; set; } = FlatButtonKind.Default;
        internal UiIcon? Icon { get; set; }
        internal UiIcon? TrailingIcon { get; set; }
        internal bool ShowChevronCorner { get; set; }
        internal bool Active { get; set; }
        internal bool ShowAmberBadge { get; set; }
        internal bool Muted { get; set; } // Looks disabled but still explains itself when clicked.
        internal bool DrawText { get; set; } = true;

        internal FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        internal void ApplyStyle(UiTheme palette, double uiScale, Color? backdrop = null)
        {
            theme = palette;
            this.backdrop = backdrop;
            scale = uiScale;
            float px = Kind == FlatButtonKind.Tile ? 11f : 12f;
            FontStyle style = Kind == FlatButtonKind.Tile || Kind == FlatButtonKind.Default ? FontStyle.Regular : FontStyle.Bold;
            UiFonts.Replace(ref font, this, px, scale, style);
            Invalidate();
        }

        internal int MeasureTextWidth()
        {
            var activeFont = font ?? Font;
            bool tight = Icon.HasValue || TrailingIcon.HasValue;
            return UiOverflowCheck.MeasureWidth(Text, activeFont, noPadding: tight);
        }

        internal void CollectTextOverflows(System.Collections.Generic.List<string> overflows, string elementName)
        {
            if (Kind == FlatButtonKind.IconOnly || !DrawText || string.IsNullOrEmpty(Text)) return;
            var activeFont = font ?? Font;
            if (activeFont == null) return;
            if (Kind == FlatButtonKind.Tile)
            {
                int avail = Math.Max(0, Width - DrawHelpers.Px(6, scale));
                UiOverflowCheck.Check(overflows, elementName, Text, activeFont, avail, noPadding: false);
            }
            else if (TrailingIcon.HasValue || Icon.HasValue)
            {
                int icoSz = DrawHelpers.Px(13, scale);
                int gap = DrawHelpers.Px(5, scale);
                int pad = DrawHelpers.Px(6, scale) * 2;
                int avail = Math.Max(0, Width - pad - icoSz - gap);
                UiOverflowCheck.Check(overflows, elementName, Text, activeFont, avail, noPadding: true);
            }
            else
            {
                UiOverflowCheck.Check(overflows, elementName, Text, activeFont, Math.Max(0, Width - DrawHelpers.Px(4, scale)), noPadding: false);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { if (!hovered) { hovered = true; Invalidate(ClientRectangle); } base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { if (hovered || pressed) { hovered = false; pressed = false; Invalidate(ClientRectangle); } base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { pressed = false; Invalidate(); base.OnMouseUp(mevent); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaintBackground(PaintEventArgs e) { } // OnPaint fills the backdrop.

        protected override void OnPaint(PaintEventArgs pevent)
        {
            var g = pevent.Graphics;
            if (theme == null)
            {
                base.OnPaintBackground(pevent);
                base.OnPaint(pevent);
                return;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var parentBg = backdrop ?? Parent?.BackColor ?? theme.Page;
            using (var bg = new SolidBrush(parentBg))
                g.FillRectangle(bg, ClientRectangle);

            var rect = new RectangleF(0, 0, Width, Height);
            float radius = Kind == FlatButtonKind.IconOnly && Active ? DrawHelpers.Px(10, scale) : DrawHelpers.Px(Kind == FlatButtonKind.Tile ? 8 : 6, scale);
            Color fill, border, fg, iconColor;
            float borderWidth = 1f;

            if (Kind == FlatButtonKind.IconOnly)
            {
                borderWidth = 0f;
                border = Color.Transparent;
                if (Active)
                {
                    fill = theme.Accent;
                    fg = iconColor = theme.OnAccent;
                }
                else
                {
                    fill = hovered || pressed ? theme.Hover : Color.Transparent;
                    fg = iconColor = hovered ? theme.Text : theme.Muted;
                }
            }
            else if (Kind == FlatButtonKind.Primary)
            {
                fill = !Enabled ? theme.GrayBg : hovered ? Blend(theme.Accent, theme.OnAccent, 0.10f) : theme.Accent;
                border = fill;
                fg = iconColor = !Enabled ? theme.Gray : theme.OnAccent;
            }
            else if (Kind == FlatButtonKind.Outline)
            {
                fill = hovered ? theme.AccentSoft : Color.Transparent;
                border = Enabled ? theme.Accent : theme.Border;
                fg = iconColor = Enabled ? theme.AccentText : theme.Muted;
            }
            else if (Kind == FlatButtonKind.Tile)
            {
                fill = hovered ? theme.Hover : theme.Card;
                border = theme.Border;
                fg = Enabled ? theme.Text : theme.Muted;
                iconColor = Enabled ? theme.Muted : theme.Border;
            }
            else
            {
                fill = !Enabled ? theme.GrayBg : hovered ? theme.Hover : theme.Card;
                border = Enabled ? theme.ControlBorder : theme.Border;
                fg = iconColor = Enabled && !Muted ? theme.Text : theme.Muted;
                if (Muted) border = theme.Border;
            }

            if (fill.A > 0) DrawHelpers.FillRounded(g, rect, radius, fill);
            if (borderWidth > 0f && border.A > 0) DrawHelpers.DrawRounded(g, rect, radius, border, Math.Max(1f, (float)Math.Round(scale)));

            if (Kind == FlatButtonKind.Tile)
            {
                int icoSz = DrawHelpers.Px(19, scale);
                int topPad = DrawHelpers.Px(10, scale);
                if (Icon.HasValue)
                    SvgIcons.Draw(g, Icon.Value, new RectangleF((Width - icoSz) / 2f, topPad, icoSz, icoSz), iconColor);
                if (ShowChevronCorner)
                {
                    int chSz = DrawHelpers.Px(12, scale);
                    SvgIcons.Draw(g, UiIcon.ChevronDown, new RectangleF(Width - chSz - DrawHelpers.Px(6, scale), DrawHelpers.Px(6, scale), chSz, chSz), theme.Muted);
                }
                var textBounds = new Rectangle(DrawHelpers.Px(3, scale), topPad + icoSz + DrawHelpers.Px(4, scale),
                    Math.Max(0, Width - DrawHelpers.Px(6, scale)), Math.Max(0, Height - (topPad + icoSz + DrawHelpers.Px(6, scale))));
                TextRenderer.DrawText(g, Text, font ?? Font, textBounds, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else if (Kind == FlatButtonKind.IconOnly || !DrawText)
            {
                if (Icon.HasValue)
                {
                    int icoSz = DrawHelpers.Px(17, scale);
                    SvgIcons.Draw(g, Icon.Value, new RectangleF((Width - icoSz) / 2f, (Height - icoSz) / 2f, icoSz, icoSz), iconColor);
                }
                if (ShowAmberBadge)
                {
                    int dot = Math.Max(7, DrawHelpers.Px(8, scale));
                    int pad = DrawHelpers.Px(4, scale);
                    var dotRect = new RectangleF(Width - dot - pad, pad, dot, dot);
                    using (var ring = new Pen(Active ? theme.Accent : theme.Bar, Math.Max(1.5f, (float)(1.5 * scale))))
                    using (var fillBrush = new SolidBrush(theme.AmberDot))
                    {
                        g.FillEllipse(fillBrush, dotRect);
                        g.DrawEllipse(ring, dotRect);
                    }
                }
            }
            else
            {
                var activeFont = font ?? Font;
                int icoSz = DrawHelpers.Px(13, scale);
                int gap = DrawHelpers.Px(5, scale);
                if (TrailingIcon.HasValue)
                {
                    var measured = TextRenderer.MeasureText(Text, activeFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    int totalW = measured.Width + gap + icoSz;
                    int startX = Math.Max(DrawHelpers.Px(6, scale), (Width - totalW) / 2);
                    TextRenderer.DrawText(g, Text, activeFont, new Rectangle(startX, 0, measured.Width + 2, Height), fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    SvgIcons.Draw(g, TrailingIcon.Value, new RectangleF(startX + measured.Width + gap, (Height - icoSz) / 2f, icoSz, icoSz), iconColor);
                }
                else if (Icon.HasValue)
                {
                    var measured = TextRenderer.MeasureText(Text, activeFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    int totalW = icoSz + gap + measured.Width;
                    int startX = Math.Max(DrawHelpers.Px(6, scale), (Width - totalW) / 2);
                    SvgIcons.Draw(g, Icon.Value, new RectangleF(startX, (Height - icoSz) / 2f, icoSz, icoSz), iconColor);
                    TextRenderer.DrawText(g, Text, activeFont, new Rectangle(startX + icoSz + gap, 0, Math.Max(0, Width - startX - icoSz - gap - 4), Height), fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                else
                {
                    TextRenderer.DrawText(g, Text, activeFont, ClientRectangle, fg,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }

            if (Focused && ShowFocusCues)
                DrawHelpers.DrawFocusRing(g, new Rectangle(1, 1, Math.Max(0, Width - 2), Math.Max(0, Height - 2)), radius, theme.Accent, scale);
        }

        private static Color Blend(Color a, Color b, float t) => Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) UiFonts.DisposeOwned(ref font);
        }
    }
}
