using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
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
        private bool hovered;
        private IntPtr listBrush;
        private readonly PopupList popup;
        private const int ColorListBox = 0x0134;
        private const int ReflectedColorListBox = 0x2000 + ColorListBox;

        internal FlatCombo()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            // The native HWND handles focus, accessibility, keyboard and list interaction;
            // only the closed surface is painted by WinForms, once per buffered paint.
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            popup = new PopupList(this);
            DrawMode = DrawMode.OwnerDrawFixed;
            IntegralHeight = false;
            Cursor = Cursors.Hand;
        }

        internal void ApplyStyle(UiTheme palette, double uiScale, Color? backdrop = null)
        {
            if (ReferenceEquals(theme, palette) && scale == uiScale && this.backdrop == backdrop) return;
            if (theme == null || theme.Field != palette.Field)
            {
                if (listBrush != IntPtr.Zero) DeleteObject(listBrush);
                listBrush = CreateSolidBrush(ColorTranslator.ToWin32(palette.Field));
            }
            theme = palette;
            this.backdrop = backdrop;
            scale = uiScale;
            UiFonts.Replace(ref font, this, 12f, scale, FontStyle.Regular);
            int itemHeight = Math.Max(16, DrawHelpers.Px(20, scale));
            if (ItemHeight != itemHeight) ItemHeight = itemHeight;
            Invalidate(ClientRectangle);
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
            if (theme == null || e.Index < 0 || e.Index >= Items.Count || (e.State & DrawItemState.ComboBoxEdit) != 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            Color fill = selected ? theme.Hover : theme.Field;
            using (var brush = new SolidBrush(fill))
                e.Graphics.FillRectangle(brush, e.Bounds);
            var textBounds = new Rectangle(e.Bounds.X + DrawHelpers.Px(6, scale), e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - DrawHelpers.Px(22, scale)), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), font ?? Font, textBounds, theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            AttachList();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            popup.ReleaseHandle();
            base.OnHandleDestroyed(e);
        }

        protected override void OnDropDown(EventArgs e)
        {
            AttachList();
            base.OnDropDown(e);
        }

        private void AttachList()
        {
            var info = new ComboInfo { Size = Marshal.SizeOf(typeof(ComboInfo)) };
            if (!GetComboBoxInfo(Handle, ref info) || info.List == IntPtr.Zero || info.List == popup.Handle) return;
            popup.ReleaseHandle();
            popup.AssignHandle(info.List);
        }

        protected override void WndProc(ref Message m)
        {
            if ((m.Msg == ColorListBox || m.Msg == ReflectedColorListBox) && listBrush != IntPtr.Zero)
            {
                SetBkColor(m.WParam, ColorTranslator.ToWin32(theme.Field));
                m.Result = listBrush;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHover(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(false); }
        private void SetHover(bool value)
        {
            if (hovered == value) return;
            hovered = value;
            Invalidate(ClientRectangle);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(ClientRectangle); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(ClientRectangle); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(ClientRectangle); }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(ClientRectangle); }
        protected override void OnPaintBackground(PaintEventArgs e) { } // OnPaint covers the entire client rect.

        protected override void OnPaint(PaintEventArgs e)
        {
            if (theme == null) { base.OnPaintBackground(e); return; }
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var parentBg = backdrop ?? Parent?.BackColor ?? theme.Card;
            float radius = DrawHelpers.Px(6, scale);
            using (var bg = new SolidBrush(parentBg))
                g.FillRectangle(bg, ClientRectangle);
            Color border = Focused ? theme.Accent : theme.ControlBorder;
            float bw = Focused ? Math.Max(1.5f, (float)(1.5 * scale)) : Math.Max(1f, (float)Math.Round(scale));
            DrawHelpers.FillAndDrawRounded(g, new RectangleF(0, 0, Width, Height), radius, Enabled && hovered ? theme.Hover : theme.Field, border, bw);

            int chevSz = DrawHelpers.Px(14, scale);
            int chevX = Width - chevSz - DrawHelpers.Px(6, scale);
            SvgIcons.Draw(g, UiIcon.ChevronDown, new RectangleF(chevX, (Height - chevSz) / 2f, chevSz, chevSz), theme.Muted);

            if (SelectedIndex >= 0 && SelectedIndex < Items.Count)
            {
                var textRect = new Rectangle(DrawHelpers.Px(8, scale), 0, Math.Max(0, chevX - DrawHelpers.Px(10, scale)), Height);
                TextRenderer.DrawText(g, GetItemText(Items[SelectedIndex]), font ?? Font, textRect, Enabled ? theme.Text : theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        // The native list owns its selection and scrolling. Replace its erase brush
        // (including the partial final row) and the system-coloured outer frame.
        private sealed class PopupList : NativeWindow
        {
            private readonly FlatCombo owner;
            internal PopupList(FlatCombo owner) => this.owner = owner;

            protected override void WndProc(ref Message m)
            {
                if (owner.listBrush != IntPtr.Zero && m.Msg == 0x0014 && GetClientRect(Handle, out var rect)) // WM_ERASEBKGND
                {
                    FillRect(m.WParam, ref rect, owner.listBrush);
                    m.Result = (IntPtr)1;
                    return;
                }
                base.WndProc(ref m);
                if (m.Msg != 0x0085 || owner.theme == null || !GetWindowRect(Handle, out var bounds)) return; // WM_NCPAINT
                var hdc = GetWindowDC(Handle);
                if (hdc == IntPtr.Zero) return;
                try
                {
                    using (var g = Graphics.FromHdc(hdc))
                    using (var pen = new Pen(owner.theme.ControlBorder))
                        g.DrawRectangle(pen, 0, 0, bounds.Right - bounds.Left - 1, bounds.Bottom - bounds.Top - 1);
                }
                finally { ReleaseDC(Handle, hdc); }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct ComboInfo { public int Size; public Rect Item, Button; public int State; public IntPtr Combo, Edit, List; }
        [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(IntPtr hwnd, ref ComboInfo info);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] private static extern int FillRect(IntPtr hdc, ref Rect rect, IntPtr brush);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int color);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
        [DllImport("gdi32.dll")] private static extern int SetBkColor(IntPtr hdc, int color);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            UiFonts.DisposeOwned(ref font);
            if (listBrush != IntPtr.Zero) DeleteObject(listBrush);
            listBrush = IntPtr.Zero;
        }
    }
}
