using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // One PHP version: filled = used, check mark = downloaded, dashed with an arrow = can be downloaded.
    internal sealed class PhpTileButton : Button
    {
        private UiTheme theme;
        private double scale = 1.0;
        private bool hovered;
        private Font font;

        internal PhpTileState State { get; set; }
        internal bool Selected { get; set; }
        internal bool Loading { get; set; }

        internal PhpTileButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
        }

        internal void ApplyStyle(UiTheme palette, double uiScale)
        {
            theme = palette;
            scale = uiScale;
            UiFonts.Replace(ref font, this, 12f, scale, State == PhpTileState.Active ? FontStyle.Bold : FontStyle.Regular);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (theme == null) { base.OnPaint(e); return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var background = new SolidBrush(theme.Card)) g.FillRectangle(background, ClientRectangle);

            // The outer ring marks the selection, so the tile itself never changes size.
            int ring = DrawHelpers.Px(2, scale);
            float line = Math.Max(1f, (float)Math.Round(scale));
            var tile = new RectangleF(ring, ring, Width - 2 * ring, Height - 2 * ring);
            float radius = DrawHelpers.Px(6, scale);
            bool active = State == PhpTileState.Active, installed = State == PhpTileState.Installed;
            var fill = active ? theme.Accent : hovered ? theme.Hover : installed ? theme.Field : theme.Card;
            var color = active ? theme.OnAccent : installed ? theme.Text : State == PhpTileState.Unusable ? theme.Amber : theme.Muted;
            DrawHelpers.FillRounded(g, tile, radius, fill);
            if (!active)
                using (var path = DrawHelpers.RoundedRect(RectangleF.Inflate(tile, -line / 2, -line / 2), radius))
                using (var pen = new Pen(State == PhpTileState.Unusable ? theme.AmberBorder : theme.ControlBorder, line))
                {
                    if (State == PhpTileState.Available) pen.DashStyle = DashStyle.Dash;
                    g.DrawPath(pen, path);
                }
            if (Selected) DrawHelpers.DrawRounded(g, new RectangleF(0, 0, Width, Height), radius + ring, theme.AccentText, Math.Max(1f, ring * 0.75f));

            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            var label = Loading ? Text + " …" : Text;
            var size = TextRenderer.MeasureText(label, font ?? Font, new Size(int.MaxValue, int.MaxValue), flags);
            UiIcon? icon = Loading ? (UiIcon?)null : installed ? UiIcon.Check : State == PhpTileState.Available ? UiIcon.Download
                : State == PhpTileState.Unusable ? UiIcon.Info : (UiIcon?)null;
            int iconSize = DrawHelpers.Px(12, scale), gap = DrawHelpers.Px(5, scale);
            int x = (Width - size.Width - (icon.HasValue ? gap + iconSize : 0)) / 2;
            TextRenderer.DrawText(g, label, font ?? Font, new Rectangle(x, 0, size.Width + 2, Height), color, TextFormatFlags.VerticalCenter | flags);
            if (icon.HasValue)
                SvgIcons.Draw(g, icon.Value, new RectangleF(x + size.Width + gap, (Height - iconSize) / 2f, iconSize, iconSize), color, 2f);
            if (Focused && ShowFocusCues && !Selected)
                DrawHelpers.DrawFocusRing(g, new Rectangle(0, 0, Width, Height), radius, theme.Accent, scale);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) UiFonts.DisposeOwned(ref font);
        }
    }
}
