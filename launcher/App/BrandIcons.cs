using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using SimpleWamp.App.Ui;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    // Single source for brand drawing:
    // - Big logo (About page, 48px+ app icon frames): embedded Artwork/logo-big.svg (256x256 with linear gradients).
    // - Tray icons (16/20/24/32 px, 5 color states + no-state): embedded pixel-grid Artwork/tray/tray3_*.svg.
    internal static class BrandIcons
    {
        private static readonly BrandArtwork BigLogoArtwork = LoadBigLogo();
        private static readonly object CacheGate = new object();
        private static readonly Dictionary<string, BrandArtwork> TrayCache = new Dictionary<string, BrandArtwork>(StringComparer.Ordinal);

        internal static BrandArtwork BigLogo => BigLogoArtwork;

        private static BrandArtwork LoadBigLogo()
        {
            try
            {
                return BrandArtwork.LoadOrPlaceholder(typeof(BrandIcons).Assembly.GetManifestResourceStream("SimpleWamp.Artwork.logo-big.svg"));
            }
            catch (Exception)
            {
                // Resource lookup itself can fail before the stream loader gets control.
                return BrandArtwork.LoadOrPlaceholder(null);
            }
        }

        internal static BrandArtwork LoadTrayTemplate(string resourceName)
        {
            lock (CacheGate)
            {
                if (TrayCache.TryGetValue(resourceName, out var cached)) return cached;
                using (var stream = typeof(BrandIcons).Assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) throw new InvalidDataException("Missing embedded tray artwork: " + resourceName);
                    using (var reader = new StreamReader(stream))
                    {
                        var parsed = BrandArtwork.Parse(reader.ReadToEnd());
                        TrayCache[resourceName] = parsed;
                        return parsed;
                    }
                }
            }
        }

        private static Color FromRgb(int rgb) => Color.FromArgb(0xFF, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        internal static void DrawLogo(Graphics g, RectangleF bounds) => DrawArtwork(g, BigLogoArtwork, bounds, crispPixelGrid: false);

        internal static void DrawArtwork(Graphics g, BrandArtwork artwork, RectangleF bounds, bool crispPixelGrid)
        {
            if (artwork == null || bounds.Width <= 0 || bounds.Height <= 0) return;
            var state = g.Save();
            try
            {
                float size = Math.Min(bounds.Width, bounds.Height);
                float scale = size / artwork.ViewBoxSize;
                float dx = bounds.X + (bounds.Width - size) / 2f;
                float dy = bounds.Y + (bounds.Height - size) / 2f;
                g.TranslateTransform(dx, dy);
                g.ScaleTransform(scale, scale);

                foreach (var shape in artwork.Shapes)
                    DrawShape(g, artwork, shape, crispPixelGrid);
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static Brush CreateFillBrush(BrandArtwork artwork, BrandShape shape, RectangleF shapeBounds)
        {
            if (!string.IsNullOrEmpty(shape.FillGradientId))
            {
                var grad = artwork.GetGradient(shape.FillGradientId);
                if (grad != null && grad.Stops.Count > 0)
                {
                    if (grad.Stops.Count == 1) return new SolidBrush(FromRgb(grad.Stops[0].Rgb));
                    float x1 = shapeBounds.X + grad.X1 * shapeBounds.Width;
                    float y1 = shapeBounds.Y + grad.Y1 * shapeBounds.Height;
                    float x2 = shapeBounds.X + grad.X2 * shapeBounds.Width;
                    float y2 = shapeBounds.Y + grad.Y2 * shapeBounds.Height;
                    if (Math.Abs(x2 - x1) < 1e-4f && Math.Abs(y2 - y1) < 1e-4f)
                        return new SolidBrush(FromRgb(grad.Stops[0].Rgb));

                    var brush = new LinearGradientBrush(new PointF(x1, y1), new PointF(x2, y2),
                        FromRgb(grad.Stops[0].Rgb), FromRgb(grad.Stops[grad.Stops.Count - 1].Rgb));
                    // TileFlipXY prevents GDI+'s 1px wrap-around seam at the end edge of exact shape bounds.
                    brush.WrapMode = WrapMode.TileFlipXY;
                    brush.InterpolationColors = BuildColorBlend(grad);
                    return brush;
                }
            }
            return shape.FillRgb.HasValue ? new SolidBrush(FromRgb(shape.FillRgb.Value)) : null;
        }

        private static ColorBlend BuildColorBlend(BrandLinearGradient grad)
        {
            var positions = new List<float>(grad.Stops.Count + 2);
            var colors = new List<Color>(grad.Stops.Count + 2);
            if (grad.Stops[0].Offset > 0f)
            {
                positions.Add(0f);
                colors.Add(FromRgb(grad.Stops[0].Rgb));
            }
            foreach (var stop in grad.Stops)
            {
                positions.Add(stop.Offset);
                colors.Add(FromRgb(stop.Rgb));
            }
            if (positions[positions.Count - 1] < 1f)
            {
                positions.Add(1f);
                colors.Add(FromRgb(grad.Stops[grad.Stops.Count - 1].Rgb));
            }
            return new ColorBlend { Positions = positions.ToArray(), Colors = colors.ToArray() };
        }

        private static void DrawShape(Graphics g, BrandArtwork artwork, BrandShape shape, bool crispPixelGrid)
        {
            if (shape.Kind == BrandShapeKind.RoundRect)
            {
                var rect = new RectangleF(shape.X, shape.Y, shape.Width, shape.Height);
                if (shape.Radius <= 0f)
                {
                    g.SmoothingMode = crispPixelGrid ? SmoothingMode.None : SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = crispPixelGrid ? PixelOffsetMode.Default : PixelOffsetMode.HighQuality;
                    using (var brush = CreateFillBrush(artwork, shape, rect))
                        if (brush != null) g.FillRectangle(brush, rect);
                    if (shape.StrokeRgb.HasValue && shape.StrokeWidth > 0f)
                        using (var pen = new Pen(FromRgb(shape.StrokeRgb.Value), shape.StrokeWidth)) g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
                }
                else
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (var path = DrawHelpers.RoundedRect(rect, shape.Radius))
                    {
                        using (var brush = CreateFillBrush(artwork, shape, rect))
                            if (brush != null) g.FillPath(brush, path);
                        if (shape.StrokeRgb.HasValue && shape.StrokeWidth > 0f)
                            using (var pen = new Pen(FromRgb(shape.StrokeRgb.Value), shape.StrokeWidth)) g.DrawPath(pen, path);
                    }
                }
            }
            else if (shape.Kind == BrandShapeKind.Circle)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                var rect = new RectangleF(shape.X - shape.Radius, shape.Y - shape.Radius, shape.Radius * 2f, shape.Radius * 2f);
                using (var brush = CreateFillBrush(artwork, shape, rect))
                    if (brush != null) g.FillEllipse(brush, rect);
                if (shape.StrokeRgb.HasValue && shape.StrokeWidth > 0f)
                    using (var pen = new Pen(FromRgb(shape.StrokeRgb.Value), shape.StrokeWidth)) g.DrawEllipse(pen, rect);
            }
            else if (shape.Kind == BrandShapeKind.Path && shape.Commands.Count > 0)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var path = BuildGraphicsPath(shape.Commands))
                {
                    var bounds = path.GetBounds();
                    using (var brush = CreateFillBrush(artwork, shape, bounds))
                        if (brush != null) g.FillPath(brush, path);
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

        internal static Icon CreateTrayIcon(TrayState state, int size)
        {
            int clamped = Math.Max(16, size);
            int grid = TrayStatus.SelectGridSize(clamped);
            var art = LoadTrayTemplate(TrayStatus.StateTemplateResourceName(grid))
                .WithRecoloredFill(TrayStatus.RunningBarRgb, TrayStatus.BarColorRgb(state));
            return RenderIcon(art, clamped, crispPixelGrid: clamped == grid);
        }

        internal static Icon CreateMultiSizeAppIcon()
        {
            // 16/20/24/32 use the crisp 3-bar no-state tile; 48/64 use the big gradient logo (no glow).
            int[] sizes = { 16, 20, 24, 32, 48, 64 };
            byte[][] pngs = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                bool small = sz <= 32;
                var art = small ? LoadTrayTemplate(TrayStatus.NoStateResourceName(sz)) : BigLogoArtwork;
                using (var bmp = RenderBitmap(art, sz, crispPixelGrid: small))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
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

        internal static Bitmap RenderBitmap(BrandArtwork artwork, int size, bool crispPixelGrid)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                DrawArtwork(g, artwork, new RectangleF(0, 0, size, size), crispPixelGrid);
            }
            return bmp;
        }

        internal static Bitmap CreateBitmapFromRaster(RasterImage image)
        {
            var bmp = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                var row = new byte[image.Width * 4];
                for (int y = 0; y < image.Height; y++)
                {
                    int srcOff = y * image.Width * 4;
                    for (int x = 0; x < image.Width; x++)
                    {
                        int s = srcOff + x * 4;
                        int d = x * 4;
                        row[d] = image.Rgba[s + 2];     // B
                        row[d + 1] = image.Rgba[s + 1]; // G
                        row[d + 2] = image.Rgba[s];     // R
                        row[d + 3] = image.Rgba[s + 3]; // A
                    }
                    Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * stride), row.Length);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return bmp;
        }

        private static Icon RenderIcon(BrandArtwork artwork, int size, bool crispPixelGrid)
        {
            using (var bmp = RenderBitmap(artwork, size, crispPixelGrid))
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
