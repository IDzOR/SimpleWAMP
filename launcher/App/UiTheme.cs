using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SimpleWamp.App
{
    internal sealed class UiTheme
    {
        internal bool Dark { get; }
        internal Color Background => ColorOf(0xf5f7fb, 0x111823);
        internal Color Surface => ColorOf(0xffffff, 0x1b2533);
        internal Color Sidebar => ColorOf(0xe9eff8, 0x151f2d);
        internal Color Text => ColorOf(0x1b2940, 0xe9eff9);
        internal Color Muted => ColorOf(0x475873, 0xa9b8cb);
        internal Color Border => ColorOf(0xafbdd0, 0x54647a);
        internal Color Selected => ColorOf(0xd6e6ff, 0x233d61);
        internal Color Accent => ColorOf(0x234f97, 0xa8caff);
        internal Color Primary => ColorOf(0x234f97, 0x335b91);
        internal Color PrimaryText => ColorOf(0xffffff, 0xe9eff9);
        internal Color Green => ColorOf(0x177449, 0x67dc9b);
        internal Color Amber => ColorOf(0x875b00, 0xf3cb72);
        internal Color Red => ColorOf(0xb72d45, 0xff8d9d);

        private UiTheme(bool dark) => Dark = dark;
        private Color ColorOf(int light, int dark) => Color.FromArgb(unchecked((int)0xff000000) | (Dark ? dark : light));

        internal static UiTheme FromSetting(string mode)
        {
            if (mode == "dark") return new UiTheme(true);
            if (mode == "light") return new UiTheme(false);
            try
            {
                var value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                return new UiTheme(value is int preference && preference == 0);
            }
            catch (System.Security.SecurityException) { return new UiTheme(false); }
            catch (System.UnauthorizedAccessException) { return new UiTheme(false); }
            catch (System.IO.IOException) { return new UiTheme(false); }
        }

        internal void ApplyTitleBar(System.IntPtr hwnd)
        {
            const int DwmwaUseImmersiveDarkMode = 20;
            int dark = Dark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int)); // Older Windows 10 builds.
        }

        internal void ApplyMenu(ContextMenuStrip menu)
        {
            menu.BackColor = Surface;
            menu.ForeColor = Text;
            menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors(this)) { RoundedEdges = false };
            foreach (ToolStripItem item in menu.Items) item.ForeColor = Text;
        }

        private sealed class MenuColors : ProfessionalColorTable
        {
            private readonly UiTheme theme;
            internal MenuColors(UiTheme theme) => this.theme = theme;
            public override Color ToolStripDropDownBackground => theme.Surface;
            public override Color MenuItemSelected => theme.Selected;
            public override Color MenuItemBorder => theme.Border;
            public override Color MenuBorder => theme.Border;
            public override Color SeparatorLight => theme.Border;
            public override Color SeparatorDark => theme.Border;
            public override Color ImageMarginGradientBegin => theme.Sidebar;
            public override Color ImageMarginGradientMiddle => theme.Sidebar;
            public override Color ImageMarginGradientEnd => theme.Sidebar;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(System.IntPtr hwnd, int attribute, ref int value, int size);
    }
}
