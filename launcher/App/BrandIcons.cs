using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using SimpleWamp.App.Ui;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    // Single pluggable source for all brand drawing (About logo, window icon, 3-state tray icons).
    // Parses embedded launcher/App/Artwork/app.svg via BrandArtwork so replacing app.svg + running
    // Artwork/generate.py updates About logo, window icon, tray icons and SimpleWAMP.exe PE icon together.
    internal static class BrandIcons
    {
        private static readonly BrandArtwork Artwork = LoadArtwork();

        private static BrandArtwork LoadArtwork()
        {
            using (var stream = typeof(BrandIcons).Assembly.GetManifestResourceStream("SimpleWamp.Artwork.app.svg"))
                return BrandArtwork.LoadOrPlaceholder(stream);
        }

        private static Color FromRgb(int rgb) => Color.FromArgb(0xFF, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        internal static void DrawLogo(Graphics g, RectangleF bounds, TrayState? badge = null)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float size = Math.Min(bounds.Width, bounds.Height);
                float scale = size / BrandArtwork.ViewBoxSize;
                float dx = bounds.X + (bounds.Width - size) / 2f;
                float dy = bounds.Y + (bounds.Height - size) / 2f;
                g.TranslateTransform(dx, dy);
                g.ScaleTransform(scale, scale);

                foreach (var shape in Artwork.Shapes)
                    DrawShape(g, shape);

                if (badge.HasValue)
                {
                    int rgb = badge.Value == TrayState.Running ? BrandArtwork.BadgeRunningRgb
                        : badge.Value == TrayState.Transition ? BrandArtwork.BadgeTransitionRgb
                        : BrandArtwork.BadgeStoppedRgb;
                    using (var ring = new SolidBrush(FromRgb(BrandArtwork.BadgeRingRgb)))
                        g.FillEllipse(ring, 35f, 35f, 28f, 28f);
                    using (var fill = new SolidBrush(FromRgb(rgb)))
                        g.FillEllipse(fill, 39f, 39f, 20f, 20f);
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static void DrawShape(Graphics g, BrandShape shape)
        {
            if (shape.Kind == BrandShapeKind.RoundRect)
            {
                var rect = new RectangleF(shape.X, shape.Y, shape.Width, shape.Height);
                if (shape.FillRgb.HasValue)
                    DrawHelpers.FillRounded(g, rect, shape.Radius, FromRgb(shape.FillRgb.Value));
                if (shape.StrokeRgb.HasValue && shape.StrokeWidth > 0f)
                    DrawHelpers.DrawRounded(g, rect, shape.Radius, FromRgb(shape.StrokeRgb.Value), shape.StrokeWidth);
            }
            else if (shape.Kind == BrandShapeKind.Circle)
            {
                var rect = new RectangleF(shape.X - shape.Radius, shape.Y - shape.Radius, shape.Radius * 2f, shape.Radius * 2f);
                if (shape.FillRgb.HasValue)
                    using (var brush = new SolidBrush(FromRgb(shape.FillRgb.Value))) g.FillEllipse(brush, rect);
                if (shape.StrokeRgb.HasValue && shape.StrokeWidth > 0f)
                    using (var pen = new Pen(FromRgb(shape.StrokeRgb.Value), shape.StrokeWidth)) g.DrawEllipse(pen, rect);
            }
            else if (shape.Kind == BrandShapeKind.Path && shape.Commands.Count > 0)
            {
                using (var path = BuildGraphicsPath(shape.Commands))
                {
                    if (shape.FillRgb.HasValue)
                        using (var brush = new SolidBrush(FromRgb(shape.FillRgb.Value))) g.FillPath(brush, path);
                    if (shape.StrokeRgb.HasValue && shape.StrokeWidth > 0f)
                        using (var pen = new Pen(FromRgb(shape.StrokeRgb.Value), shape.StrokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                            g.DrawPath(pen, path);
                }
            }
        }

        private static GraphicsPath BuildGraphicsPath(IReadOnlyList<PathCommand> commands)
        {
            var path = new GraphicsPath();
            float cx = 0f, cy = 0f;
            bool started = false;
            foreach (var c in commands)
            {
                var v = c.Values;
                switch (c.Kind)
                {
                    case PathCommandKind.MoveTo:
                        path.StartFigure();
                        cx = v[0]; cy = v[1];
                        started = true;
                        break;
                    case PathCommandKind.LineTo:
                        if (!started) { path.StartFigure(); started = true; }
                        path.AddLine(cx, cy, v[0], v[1]);
                        cx = v[0]; cy = v[1];
                        break;
                    case PathCommandKind.CubicTo:
                        if (!started) { path.StartFigure(); started = true; }
                        path.AddBezier(cx, cy, v[0], v[1], v[2], v[3], v[4], v[5]);
                        cx = v[4]; cy = v[5];
                        break;
                    case PathCommandKind.QuadTo:
                        if (!started) { path.StartFigure(); started = true; }
                        // Elevate quadratic Bezier (cx,cy -> qx,qy -> x,y) to exact cubic Bezier.
                        float c1x = cx + (2f / 3f) * (v[0] - cx), c1y = cy + (2f / 3f) * (v[1] - cy);
                        float c2x = v[2] + (2f / 3f) * (v[0] - v[2]), c2y = v[3] + (2f / 3f) * (v[1] - v[3]);
                        path.AddBezier(cx, cy, c1x, c1y, c2x, c2y, v[2], v[3]);
                        cx = v[2]; cy = v[3];
                        break;
                    case PathCommandKind.Close:
                        path.CloseFigure();
                        break;
                }
            }
            return path;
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
