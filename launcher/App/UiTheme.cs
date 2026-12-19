using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class UiTheme
    {
        internal bool Dark { get; }

        // Exact V2 "Lišta" light tokens and v8 dark "Střední" tokens from DESIGN-NOTES.md.
        internal Color Page => ColorOf(0xF1F4F8, 0x262A32);
        internal Color Card => ColorOf(0xFFFFFF, 0x30353F);
        internal Color Bar => ColorOf(0xFFFFFF, 0x21252C);
        internal Color Border => ColorOf(0xD5DCE6, 0x444B58);
        internal Color BorderSubtle => ColorOf(0xE4E9F0, 0x414753);
        internal Color ControlBorder => ColorOf(0xB8C3D2, 0x8490A1);
        internal Color Text => ColorOf(0x1B2230, 0xECEFF4);
        internal Color Muted => ColorOf(0x5B6577, 0xA9B2C0);
        internal Color Accent => ColorOf(0x4F46E5, 0x8B93FF);
        internal Color AccentText => ColorOf(0x4F46E5, 0xB8BEFF);
        internal Color AccentSoft => ColorOf(0xEDEEFC, 0x393D60);
        internal Color OnAccent => ColorOf(0xFFFFFF, 0x171B36);
        internal Color Field => ColorOf(0xFFFFFF, 0x252932);
        internal Color Hover => ColorOf(0xF4F6FA, 0x3A414D);
        internal Color Green => ColorOf(0x15803D, 0x79E5A0);
        internal Color GreenBg => ColorOf(0xE6F5EC, 0x244134);
        internal Color Amber => ColorOf(0x9A5A00, 0xFFD37B);
        internal Color AmberBg => ColorOf(0xFEF3DC, 0x3C3020);
        internal Color AmberBorder => ColorOf(0xE3A93A, 0x9D793D);
        internal Color AmberDot => ColorOf(0xE8A317, 0xFFD37B);
        internal Color Red => ColorOf(0xC62828, 0xFF9B9E);
        internal Color RedBg => ColorOf(0xFDECEC, 0x4C2B33);
        internal Color Gray => ColorOf(0x6B7280, 0xA9B2C0);
        internal Color GrayBg => ColorOf(0xECEFF3, 0x3A414D);
        internal Color TrackOff => ColorOf(0xC3CDD9, 0x808C9E);
        internal Color ThumbOff => ColorOf(0xFFFFFF, 0xFFFFFF);
        internal Color ThumbOn => ColorOf(0xFFFFFF, 0x171B36);

        private UiTheme(bool dark) => Dark = dark;
        private Color ColorOf(int light, int dark) => Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light));

        internal static UiTheme FromSetting(string mode)
        {
            if (mode != "system") return new UiTheme(ThemePreference.IsDark(mode, null));
            try
            {
                var value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                return new UiTheme(ThemePreference.IsDark(mode, value));
            }
            catch (System.Security.SecurityException) { return new UiTheme(false); }
            catch (System.UnauthorizedAccessException) { return new UiTheme(false); }
            catch (System.IO.IOException) { return new UiTheme(false); }
        }

        internal void ApplyTitleBar(IntPtr hwnd)
        {
            const int DwmwaUseImmersiveDarkMode = 20;
            int dark = Dark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int)); // Older Windows 10 builds.
        }

        internal void ApplyMenu(ContextMenuStrip menu)
        {
            if (menu == null) return;
            menu.BackColor = Card;
            menu.ForeColor = Text;
            menu.DropShadowEnabled = false;
            menu.Renderer = new MenuRenderer(this);
        }

        // Used only by --render-screenshots (Windows CI), on the same menus used by the real app.
        internal void CaptureMenu(ContextMenuStrip menu, string path)
        {
            var offscreen = new Point(-16000, -16000);
            menu.Show(offscreen);
            try
            {
                menu.Location = offscreen;
                using (var bitmap = new Bitmap(menu.Width, menu.Height))
                {
                    menu.DrawToBitmap(bitmap, new Rectangle(Point.Empty, menu.Size));
                    bitmap.Save(path, ImageFormat.Png);
                    int checkedRows = 0;
                    foreach (ToolStripItem item in menu.Items)
                    {
                        if (!(item is ToolStripMenuItem) || item.Selected || !item.Available) continue;
                        int y = item.Bounds.Top + 2;
                        int gutter = bitmap.GetPixel(6, y).ToArgb();
                        int itemBackground = bitmap.GetPixel(bitmap.Width - 8, y).ToArgb();
                        if (gutter != itemBackground || itemBackground != Card.ToArgb())
                            throw new InvalidDataException("Menu icon gutter and item background differ: " + path);
                        checkedRows++;
                    }
                    if (checkedRows == 0) throw new InvalidDataException("No unselected menu row sampled: " + path);
                }
            }
            finally { menu.Close(); }
        }

        private sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            private readonly UiTheme theme;
            internal MenuRenderer(UiTheme theme) : base(new MenuColors(theme))
            {
                this.theme = theme;
                RoundedEdges = false;
            }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {
                using (var fill = new SolidBrush(theme.Card)) e.Graphics.FillRectangle(fill, e.AffectedBounds);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? theme.Text : theme.Muted;
                base.OnRenderItemText(e);
            }
        }

        private sealed class MenuColors : ProfessionalColorTable
        {
            private readonly UiTheme theme;
            internal MenuColors(UiTheme theme) { this.theme = theme; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground => theme.Card;
            public override Color MenuItemSelected => theme.Hover;
            public override Color MenuItemSelectedGradientBegin => theme.Hover;
            public override Color MenuItemSelectedGradientEnd => theme.Hover;
            public override Color MenuItemPressedGradientBegin => theme.AccentSoft;
            public override Color MenuItemPressedGradientMiddle => theme.AccentSoft;
            public override Color MenuItemPressedGradientEnd => theme.AccentSoft;
            public override Color MenuItemBorder => theme.Border;
            public override Color MenuBorder => theme.Border;
            public override Color SeparatorLight => theme.BorderSubtle;
            public override Color SeparatorDark => theme.BorderSubtle;
            public override Color ImageMarginGradientBegin => theme.Card;
            public override Color ImageMarginGradientMiddle => theme.Card;
            public override Color ImageMarginGradientEnd => theme.Card;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
