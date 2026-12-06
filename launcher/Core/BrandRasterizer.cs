using System;
using System.Collections.Generic;

namespace SimpleWamp.Core
{
    public sealed class RasterImage
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Rgba { get; }

        public RasterImage(int width, int height, byte[] rgba)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (rgba == null || rgba.Length != width * height * 4) throw new ArgumentException("Invalid RGBA buffer length.", nameof(rgba));
            Width = width;
            Height = height;
            Rgba = rgba;
        }

        public void GetPixel(int x, int y, out byte r, out byte g, out byte b, out byte a)
        {
            int i = (y * Width + x) * 4;
            r = Rgba[i];
            g = Rgba[i + 1];
            b = Rgba[i + 2];
            a = Rgba[i + 3];
        }

        public int GetRgb(int x, int y)
        {
            int i = (y * Width + x) * 4;
            return (Rgba[i] << 16) | (Rgba[i + 1] << 8) | Rgba[i + 2];
        }

        public byte GetAlpha(int x, int y) => Rgba[(y * Width + x) * 4 + 3];
    }

    // Pure dependency-free supersampled software rasterizer for BrandArtwork (supports solid fills & objectBoundingBox linearGradient).
    public static class BrandRasterizer
    {
        private sealed class Poly
        {
            public float[] Xs;
            public float[] Ys;
            public float MinX, MinY, MaxX, MaxY;
        }

        private sealed class CompiledShape
        {
            public BrandShapeKind Kind;
            public float Cx, Cy, HalfW, HalfH, Radius;
            public float MinX, MinY, MaxX, MaxY, Width, Height;
            public int SolidRgb;
            public BrandLinearGradient Gradient;
            public List<Poly> Polys;
        }

        public static RasterImage Rasterize(BrandArtwork artwork, int size, int samples = 3)
        {
            if (artwork == null) throw new ArgumentNullException(nameof(artwork));
            if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
            if (samples < 1) throw new ArgumentOutOfRangeException(nameof(samples));

            var compiled = Compile(artwork);
            var rgba = new byte[size * size * 4];
            float vb = artwork.ViewBoxSize;
            float invDenom = vb / (size * samples);
            int totalSamples = samples * samples;

            var coords = new float[size * samples];
            for (int i = 0; i < coords.Length; i++) coords[i] = (i + 0.5f) * invDenom;

            for (int y = 0; y < size; y++)
            {
                int yBase = y * samples;
                int rowOff = y * size * 4;
                for (int x = 0; x < size; x++)
                {
                    int xBase = x * samples;
                    int sumR = 0, sumG = 0, sumB = 0, coverage = 0;

                    for (int oy = 0; oy < samples; oy++)
                    {
                        float sy = coords[yBase + oy];
                        for (int ox = 0; ox < samples; ox++)
                        {
                            float sx = coords[xBase + ox];
                            for (int sIdx = compiled.Count - 1; sIdx >= 0; sIdx--)
                            {
                                var sh = compiled[sIdx];
                                if (sx < sh.MinX || sx > sh.MaxX || sy < sh.MinY || sy > sh.MaxY) continue;
                                if (!Hit(sh, sx, sy)) continue;

                                int rgb = sh.Gradient != null
                                    ? sh.Gradient.SampleAt(sx, sy, sh.MinX, sh.MinY, sh.Width, sh.Height)
                                    : sh.SolidRgb;
                                sumR += (rgb >> 16) & 0xFF;
                                sumG += (rgb >> 8) & 0xFF;
                                sumB += rgb & 0xFF;
                                coverage++;
                                break;
                            }
                        }
                    }

                    int p = rowOff + x * 4;
                    if (coverage > 0)
                    {
                        int half = coverage / 2;
                        rgba[p] = (byte)((sumR + half) / coverage);
                        rgba[p + 1] = (byte)((sumG + half) / coverage);
                        rgba[p + 2] = (byte)((sumB + half) / coverage);
                        rgba[p + 3] = (byte)Math.Round(255.0 * coverage / totalSamples);
                    }
                }
            }
            return new RasterImage(size, size, rgba);
        }

        private static List<CompiledShape> Compile(BrandArtwork artwork)
        {
            var list = new List<CompiledShape>(artwork.Shapes.Count);
            foreach (var s in artwork.Shapes)
            {
                BrandLinearGradient grad = s.FillGradientId != null ? artwork.GetGradient(s.FillGradientId) : null;
                if (grad == null && !s.FillRgb.HasValue) continue;

                if (s.Kind == BrandShapeKind.RoundRect)
                {
                    list.Add(new CompiledShape
                    {
                        Kind = BrandShapeKind.RoundRect,
                        Cx = s.X + s.Width * 0.5f,
                        Cy = s.Y + s.Height * 0.5f,
                        HalfW = s.Width * 0.5f,
                        HalfH = s.Height * 0.5f,
                        Radius = s.Radius,
                        MinX = s.X,
                        MinY = s.Y,
                        MaxX = s.X + s.Width,
                        MaxY = s.Y + s.Height,
                        Width = s.Width,
                        Height = s.Height,
                        SolidRgb = s.FillRgb ?? 0,
                        Gradient = grad
                    });
                }
                else if (s.Kind == BrandShapeKind.Circle)
                {
                    list.Add(new CompiledShape
                    {
                        Kind = BrandShapeKind.Circle,
                        Cx = s.X,
                        Cy = s.Y,
                        Radius = s.Radius,
                        MinX = s.X - s.Radius,
                        MinY = s.Y - s.Radius,
                        MaxX = s.X + s.Radius,
                        MaxY = s.Y + s.Radius,
                        Width = s.Radius * 2f,
                        Height = s.Radius * 2f,
                        SolidRgb = s.FillRgb ?? 0,
                        Gradient = grad
                    });
                }
                else if (s.Kind == BrandShapeKind.Path && s.Commands.Count > 0)
                {
                    var polys = FlattenPath(s.Commands);
                    if (polys.Count == 0) continue;
                    float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                    foreach (var p in polys)
                    {
                        if (p.MinX < minX) minX = p.MinX;
                        if (p.MinY < minY) minY = p.MinY;
                        if (p.MaxX > maxX) maxX = p.MaxX;
                        if (p.MaxY > maxY) maxY = p.MaxY;
                    }
                    list.Add(new CompiledShape
                    {
                        Kind = BrandShapeKind.Path,
                        MinX = minX,
                        MinY = minY,
                        MaxX = maxX,
                        MaxY = maxY,
                        Width = maxX - minX,
                        Height = maxY - minY,
                        SolidRgb = s.FillRgb ?? 0,
                        Gradient = grad,
                        Polys = polys
                    });
                }
            }
            return list;
        }

        private static bool Hit(CompiledShape sh, float sx, float sy)
        {
            if (sh.Kind == BrandShapeKind.Circle)
            {
                float dx = sx - sh.Cx, dy = sy - sh.Cy;
                return dx * dx + dy * dy <= sh.Radius * sh.Radius;
            }
            if (sh.Kind == BrandShapeKind.RoundRect)
            {
                float dx = Math.Max(0f, Math.Abs(sx - sh.Cx) - sh.HalfW + sh.Radius);
                float dy = Math.Max(0f, Math.Abs(sy - sh.Cy) - sh.HalfH + sh.Radius);
                return dx * dx + dy * dy <= sh.Radius * sh.Radius;
            }
            bool inside = false;
            foreach (var poly in sh.Polys)
            {
                if (sx < poly.MinX || sx > poly.MaxX || sy < poly.MinY || sy > poly.MaxY) continue;
                if (PointInPoly(sx, sy, poly)) inside = !inside;
            }
            return inside;
        }

        private static bool PointInPoly(float px, float py, Poly poly)
        {
            bool inside = false;
            var xs = poly.Xs;
            var ys = poly.Ys;
            int n = xs.Length;
            int j = n - 1;
            for (int i = 0; i < n; i++)
            {
                float yi = ys[i], yj = ys[j];
                if ((yi > py) != (yj > py))
                {
                    float xIntersect = (xs[j] - xs[i]) * (py - yi) / (yj - yi) + xs[i];
                    if (px < xIntersect) inside = !inside;
                }
                j = i;
            }
            return inside;
        }

        private static List<Poly> FlattenPath(IReadOnlyList<PathCommand> commands)
        {
            var polys = new List<Poly>();
            var curX = new List<float>();
            var curY = new List<float>();
            float cx = 0f, cy = 0f, sx = 0f, sy = 0f;

            void Flush()
            {
                if (curX.Count >= 3)
                {
                    var xs = curX.ToArray();
                    var ys = curY.ToArray();
                    float minX = xs[0], maxX = xs[0], minY = ys[0], maxY = ys[0];
                    for (int i = 1; i < xs.Length; i++)
                    {
                        if (xs[i] < minX) minX = xs[i];
                        if (xs[i] > maxX) maxX = xs[i];
                        if (ys[i] < minY) minY = ys[i];
                        if (ys[i] > maxY) maxY = ys[i];
                    }
                    polys.Add(new Poly { Xs = xs, Ys = ys, MinX = minX, MinY = minY, MaxX = maxX, MaxY = maxY });
                }
                curX.Clear();
                curY.Clear();
            }

            foreach (var c in commands)
            {
                var v = c.Values;
                switch (c.Kind)
                {
                    case PathCommandKind.MoveTo:
                        Flush();
                        cx = sx = v[0];
                        cy = sy = v[1];
                        curX.Add(cx); curY.Add(cy);
                        break;
                    case PathCommandKind.LineTo:
                        cx = v[0]; cy = v[1];
                        curX.Add(cx); curY.Add(cy);
                        break;
                    case PathCommandKind.CubicTo:
                    {
                        float p0x = cx, p0y = cy;
                        float x1 = v[0], y1 = v[1], x2 = v[2], y2 = v[3], x = v[4], y = v[5];
                        const int steps = 24;
                        for (int k = 1; k <= steps; k++)
                        {
                            float t = k / (float)steps;
                            float mt = 1f - t;
                            float mt2 = mt * mt, t2 = t * t;
                            curX.Add(mt2 * mt * p0x + 3f * mt2 * t * x1 + 3f * mt * t2 * x2 + t2 * t * x);
                            curY.Add(mt2 * mt * p0y + 3f * mt2 * t * y1 + 3f * mt * t2 * y2 + t2 * t * y);
                        }
                        cx = x; cy = y;
                        break;
                    }
                    case PathCommandKind.QuadTo:
                    {
                        float p0x = cx, p0y = cy;
                        float x1 = v[0], y1 = v[1], x = v[2], y = v[3];
                        const int steps = 16;
                        for (int k = 1; k <= steps; k++)
                        {
                            float t = k / (float)steps;
                            float mt = 1f - t;
                            curX.Add(mt * mt * p0x + 2f * mt * t * x1 + t * t * x);
                            curY.Add(mt * mt * p0y + 2f * mt * t * y1 + t * t * y);
                        }
                        cx = x; cy = y;
                        break;
                    }
                    case PathCommandKind.Close:
                        cx = sx; cy = sy;
                        Flush();
                        break;
                }
            }
            Flush();
            return polys;
        }
    }
}
