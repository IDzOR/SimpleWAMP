using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using SimpleWamp.App.Ui;

namespace SimpleWamp.App
{
    // Single pluggable source for all brand drawing (About logo, window icon, 3-state tray icons).
    // Current placeholder: dark rounded tile with two server bars + optional status badge.
    // Final logo artwork (SPEC D-R3-14) can be swapped by replacing only the shape table below.
    internal static class BrandIcons
    {
        private static readonly Color TileColor = Color.FromArgb(0x1C, 0x31, 0x55);
        private static readonly Color TopBarColor = Color.FromArgb(0xE6, 0xF1, 0xFF);
        private static readonly Color BottomBarColor = Color.FromArgb(0x91, 0xBC, 0xFF);
        private static readonly Color IndicatorColor = Color.FromArgb(0x23, 0x4A, 0x84);
        private static readonly Color RunningBadge = Color.FromArgb(0x38, 0xCE, 0x88);
        private static readonly Color StoppedBadge = Color.FromArgb(0xF5, 0x6B, 0x75);
        private static readonly Color TransitionBadge = Color.FromArgb(0xF2, 0xBF, 0x57);

        internal static void DrawLogo(Graphics g, RectangleF bounds, TrayState? badge = null)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float size = Math.Min(bounds.Width, bounds.Height);
                float scale = size / 64f;
                float dx = bounds.X + (bounds.Width - size) / 2f;
                float dy = bounds.Y + (bounds.Height - size) / 2f;
                g.TranslateTransform(dx, dy);
                g.ScaleTransform(scale, scale);

                DrawHelpers.FillRounded(g, new RectangleF(3f, 3f, 58f, 58f), 13f, TileColor);
                DrawHelpers.FillRounded(g, new RectangleF(13f, 16f, 38f, 13f), 4f, TopBarColor);
                DrawHelpers.FillRounded(g, new RectangleF(13f, 35f, 38f, 13f), 4f, BottomBarColor);
                using (var dot = new SolidBrush(IndicatorColor))
                {
                    g.FillEllipse(dot, 18.5f, 20f, 5f, 5f);
                    g.FillEllipse(dot, 18.5f, 39f, 5f, 5f);
                }

                if (badge.HasValue)
                {
                    Color color = badge.Value == TrayState.Running ? RunningBadge
                        : badge.Value == TrayState.Transition ? TransitionBadge
                        : StoppedBadge;
                    using (var ring = new SolidBrush(TileColor))
                        g.FillEllipse(ring, 35f, 35f, 28f, 28f);
                    using (var fill = new SolidBrush(color))
                        g.FillEllipse(fill, 39f, 39f, 20f, 20f);
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        internal static Icon CreateAppIcon(int size = 32) => RenderIcon(size, null);

        internal static Icon CreateTrayIcon(TrayState state, int size) => RenderIcon(Math.Max(16, size), state);

        internal static Icon CreateMultiSizeAppIcon()
        {
            // Embed 16, 20, 24, 32, 48 frames into an in-memory ICO so Windows selects the exact DPI frame for titlebar/taskbar.
            int[] sizes = { 16, 20, 24, 32, 48 };
            byte[][] pngs = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                using (var bmp = RenderBitmap(sizes[i], null))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    pngs[i] = ms.ToArray();
                }
            }

            using (var ico = new MemoryStream())
            using (var writer = new BinaryWriter(ico))
            {
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)sizes.Length);
                int offset = 6 + sizes.Length * 16;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    writer.Write(dim);
                    writer.Write(dim);
                    writer.Write((byte)0);
                    writer.Write((byte)0);
                    writer.Write((ushort)1);
                    writer.Write((ushort)32);
                    writer.Write(pngs[i].Length);
                    writer.Write(offset);
                    offset += pngs[i].Length;
                }
                for (int i = 0; i < sizes.Length; i++) writer.Write(pngs[i]);
                writer.Flush();
                ico.Position = 0;
                return new Icon(ico);
            }
        }

        internal static Bitmap RenderBitmap(int size, TrayState? badge)
        {
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                DrawLogo(g, new RectangleF(0, 0, size, size), badge);
            }
            return bmp;
        }

        private static Icon RenderIcon(int size, TrayState? badge)
        {
            using (var bmp = RenderBitmap(size, badge))
            {
                IntPtr hicon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hicon))
                        return (Icon)temp.Clone();
                }
                finally
                {
                    DestroyIcon(hicon);
                }
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
