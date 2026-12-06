using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SimpleWamp.App.Ui
{
    // Owner-drawn DropDownList ComboBox with explicit scaled ItemHeight and V2 rounded border + chevron.
    internal sealed class FlatCombo : ComboBox
    {
        private UiTheme theme;
        private double scale = 1.0;
        private Font font;
        private Color? backdrop;

        internal FlatCombo()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            DrawMode = DrawMode.OwnerDrawFixed;
            IntegralHeight = false;
            Cursor = Cursors.Hand;
        }

        internal void ApplyStyle(UiTheme palette, double uiScale, Color? backdrop = null)
        {
            theme = palette;
            this.backdrop = backdrop;
            scale = uiScale;
            UiFonts.Replace(ref font, this, 12f, scale, FontStyle.Regular);
            BackColor = theme.Field;
            ForeColor = theme.Text;
            // ItemHeight directly determines ComboBox rendered height (+6px native border). Keep exact 26px@100%.
            ItemHeight = Math.Max(16, DrawHelpers.Px(20, scale));
            Invalidate();
        }

        internal int ChromeWidth(double uiScale) =>
            DrawHelpers.Px(8, uiScale) + DrawHelpers.Px(14, uiScale) + DrawHelpers.Px(6, uiScale) + DrawHelpers.Px(4, uiScale);

        internal int MeasureMinWidth(double uiScale)
        {
            var activeFont = font ?? Font;
            int maxText = 0;
            for (int i = 0; i < Items.Count; i++)
                maxText = Math.Max(maxText, UiOverflowCheck.MeasureWidth(GetItemText(Items[i]), activeFont, noPadding: false));
            return maxText + ChromeWidth(uiScale);
        }

        internal void CollectTextOverflows(System.Collections.Generic.List<string> overflows, string elementName)
        {
            var activeFont = font ?? Font;
            if (activeFont == null) return;
            int chevSz = DrawHelpers.Px(14, scale);
            int chevX = Width - chevSz - DrawHelpers.Px(6, scale);
            int textAvail = Math.Max(0, chevX - DrawHelpers.Px(10, scale));
            for (int i = 0; i < Items.Count; i++)
                UiOverflowCheck.Check(overflows, elementName + "[" + i + "]", GetItemText(Items[i]), activeFont, textAvail, noPadding: false);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (theme == null || e.Index < 0 || e.Index >= Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            Color fill = selected ? theme.Hover : theme.Field;
            using (var brush = new SolidBrush(fill))
                e.Graphics.FillRectangle(brush, e.Bounds);
            var textBounds = new Rectangle(e.Bounds.X + DrawHelpers.Px(6, scale), e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - DrawHelpers.Px(22, scale)), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), font ?? Font, textBounds, theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            const int WM_PAINT = 0x000F;
            if (m.Msg == WM_PAINT && theme != null)
            {
                using (var g = Graphics.FromHwnd(Handle))
                    PaintOverlay(g);
            }
        }

        private void PaintOverlay(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var parentBg = backdrop ?? Parent?.BackColor ?? theme.Card;
            float radius = DrawHelpers.Px(6, scale);
            using (var bg = new SolidBrush(parentBg))
                g.FillRectangle(bg, ClientRectangle);
            Color border = Focused ? theme.Accent : theme.ControlBorder;
            float bw = Focused ? Math.Max(1.5f, (float)(1.5 * scale)) : Math.Max(1f, (float)Math.Round(scale));
            DrawHelpers.FillAndDrawRounded(g, new RectangleF(0, 0, Width, Height), radius, theme.Field, border, bw);

            int chevSz = DrawHelpers.Px(14, scale);
            int chevX = Width - chevSz - DrawHelpers.Px(6, scale);
            SvgIcons.Draw(g, UiIcon.ChevronDown, new RectangleF(chevX, (Height - chevSz) / 2f, chevSz, chevSz), theme.Muted);

            if (SelectedIndex >= 0 && SelectedIndex < Items.Count)
            {
                var textRect = new Rectangle(DrawHelpers.Px(8, scale), 0, Math.Max(0, chevX - DrawHelpers.Px(10, scale)), Height);
                TextRenderer.DrawText(g, GetItemText(Items[SelectedIndex]), font ?? Font, textRect, theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) UiFonts.DisposeOwned(ref font);
        }
    }
}
