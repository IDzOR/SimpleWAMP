using System;

namespace SimpleWamp.Core
{
    public sealed class GlowImage
    {
        public RasterImage Image { get; }
        public int LogoSize { get; }
        public int Padding { get; }
        public int BlurRadius { get; }
        public float AlphaScale { get; }

        public GlowImage(RasterImage image, int logoSize, int padding, int blurRadius, float alphaScale)
        {
            Image = image ?? throw new ArgumentNullException(nameof(image));
            LogoSize = logoSize;
            Padding = padding;
            BlurRadius = blurRadius;
            AlphaScale = alphaScale;
        }
    }

    // Pure dependency-free soft glow generator for the About page big logo (never used for tray/window/exe/README).
    // Blurs the rasterized logo alpha channel with 3x separable box blur and colors it horizontally with the 'frame' gradient.
    public static class BrandGlow
    {
        public const float RadiusRatio = 0.09f;
        public const int BlurPasses = 3;
        public const float DarkAlphaScale = 0.40f;
        public const float LightAlphaScale = 0.22f;

        private static readonly BrandLinearGradient FallbackFrameGradient = new BrandLinearGradient(
            "frame", 0f, 0f, 1f, 0f,
            new[]
            {
                new BrandGradientStop(0f, 0x48DBFA),
                new BrandGradientStop(0.5f, 0x627FF3),
                new BrandGradientStop(1f, 0xAF6AF3)
            });

        public static int ComputeRadius(int logoSize)
        {
            if (logoSize <= 0) throw new ArgumentOutOfRangeException(nameof(logoSize));
            return Math.Max(1, (int)Math.Round(logoSize * RadiusRatio));
        }

        public static int ComputePadding(int blurRadius) => blurRadius * BlurPasses + 1;

        public static float AlphaScaleForTheme(bool isDark) => isDark ? DarkAlphaScale : LightAlphaScale;

        public static GlowImage Render(BrandArtwork artwork, int logoSize, bool isDark, int samples = 3)
        {
            if (artwork == null) throw new ArgumentNullException(nameof(artwork));
            if (logoSize <= 0) throw new ArgumentOutOfRangeException(nameof(logoSize));

            var logo = BrandRasterizer.Rasterize(artwork, logoSize, samples);
            var gradient = artwork.GetGradient("frame") ?? FallbackFrameGradient;
            return RenderFromRaster(logo, gradient, isDark);
        }

        public static GlowImage RenderFromRaster(RasterImage logo, BrandLinearGradient gradient, bool isDark)
        {
            if (logo == null) throw new ArgumentNullException(nameof(logo));
            if (logo.Width != logo.Height) throw new ArgumentException("Logo raster must be square.", nameof(logo));

            int logoSize = logo.Width;
            int radius = ComputeRadius(logoSize);
            int pad = ComputePadding(radius);
            int w = logoSize + pad * 2;
            int h = logoSize + pad * 2;

            var srcAlpha = new float[w * h];
            for (int y = 0; y < logoSize; y++)
            {
                int dstRow = (y + pad) * w + pad;
                int srcRow = y * logoSize * 4;
                for (int x = 0; x < logoSize; x++)
                    srcAlpha[dstRow + x] = logo.Rgba[srcRow + x * 4 + 3] / 255f;
            }

            var blurred = BlurAlpha(srcAlpha, w, h, radius, BlurPasses);
            var grad = gradient ?? FallbackFrameGradient;
            float alphaScale = AlphaScaleForTheme(isDark);
            var rgba = new byte[w * h * 4];

            // Precompute horizontal gradient color per column mapped across the logo span [pad .. pad + logoSize - 1].
            var colRgb = new int[w];
            float denom = Math.Max(1, logoSize - 1);
            for (int x = 0; x < w; x++)
            {
                float t = (x - pad) / denom;
                if (t < 0f) t = 0f;
                else if (t > 1f) t = 1f;
                colRgb[x] = grad.SampleRgb(t);
            }

            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int outRow = row * 4;
                for (int x = 0; x < w; x++)
                {
                    float aNorm = blurred[row + x] * alphaScale;
                    if (aNorm <= 0f) continue;
                    if (aNorm > 1f) aNorm = 1f;
                    byte a = (byte)Math.Round(aNorm * 255f);
                    if (a == 0) continue;
                    int rgb = colRgb[x];
                    int p = outRow + x * 4;
                    rgba[p] = (byte)((rgb >> 16) & 0xFF);
                    rgba[p + 1] = (byte)((rgb >> 8) & 0xFF);
                    rgba[p + 2] = (byte)(rgb & 0xFF);
                    rgba[p + 3] = a;
                }
            }

            return new GlowImage(new RasterImage(w, h, rgba), logoSize, pad, radius, alphaScale);
        }

        // Separable zero-padded box blur repeated `passes` times (default 3x -> smooth Gaussian-like kernel).
        public static float[] BlurAlpha(float[] alpha, int width, int height, int radius, int passes = BlurPasses)
        {
            if (alpha == null) throw new ArgumentNullException(nameof(alpha));
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (alpha.Length != width * height) throw new ArgumentException("Alpha buffer size mismatch.", nameof(alpha));
            if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
            if (passes < 0) throw new ArgumentOutOfRangeException(nameof(passes));

            var cur = new float[alpha.Length];
            Array.Copy(alpha, cur, alpha.Length);
            if (radius == 0 || passes == 0) return cur;

            var tmp = new float[alpha.Length];
            double invWindow = 1.0 / (2 * radius + 1);

            for (int p = 0; p < passes; p++)
            {
                // Horizontal pass with zero boundary.
                for (int y = 0; y < height; y++)
                {
                    int row = y * width;
                    double sum = 0.0;
                    int rightInit = Math.Min(width - 1, radius);
                    for (int k = 0; k <= rightInit; k++) sum += cur[row + k];
                    for (int x = 0; x < width; x++)
                    {
                        tmp[row + x] = (float)(sum * invWindow);
                        int removeIdx = x - radius;
                        if (removeIdx >= 0) sum -= cur[row + removeIdx];
                        int addIdx = x + radius + 1;
                        if (addIdx < width) sum += cur[row + addIdx];
                    }
                }

                // Vertical pass with zero boundary.
                for (int x = 0; x < width; x++)
                {
                    double sum = 0.0;
                    int bottomInit = Math.Min(height - 1, radius);
                    for (int k = 0; k <= bottomInit; k++) sum += tmp[k * width + x];
                    for (int y = 0; y < height; y++)
                    {
                        cur[y * width + x] = (float)(sum * invWindow);
                        int removeIdx = y - radius;
                        if (removeIdx >= 0) sum -= tmp[removeIdx * width + x];
                        int addIdx = y + radius + 1;
                        if (addIdx < height) sum += tmp[addIdx * width + x];
                    }
                }
            }
            return cur;
        }
    }
}
