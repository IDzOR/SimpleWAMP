using System;
using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class BrandGlowTests
    {
        private static BrandArtwork LoadBigLogo()
        {
            var svgPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "App", "Artwork", "logo-big.svg"));
            Assert.True(File.Exists(svgPath), "Missing " + svgPath);
            return BrandArtwork.Parse(File.ReadAllText(svgPath));
        }

        private static void AssertRgbNear(int expectedRgb, int actualRgb, int tolerance, string label)
        {
            int er = (expectedRgb >> 16) & 0xFF, eg = (expectedRgb >> 8) & 0xFF, eb = expectedRgb & 0xFF;
            int ar = (actualRgb >> 16) & 0xFF, ag = (actualRgb >> 8) & 0xFF, ab = actualRgb & 0xFF;
            Assert.True(Math.Abs(er - ar) <= tolerance && Math.Abs(eg - ag) <= tolerance && Math.Abs(eb - ab) <= tolerance,
                $"{label}: expected #{expectedRgb:X6} got #{actualRgb:X6} (tol={tolerance})");
        }

        [Fact]
        public void BlurAlphaPreservesTotalAlphaSumWithinTolerance()
        {
            int radius = 4;
            int pad = BrandGlow.ComputePadding(radius);
            int size = 32;
            int w = size + pad * 2;
            var alpha = new float[w * w];
            double srcSum = 0.0;
            for (int y = pad + 6; y < pad + 26; y++)
            for (int x = pad + 6; x < pad + 26; x++)
            {
                alpha[y * w + x] = 1f;
                srcSum += 1.0;
            }

            var blurred = BrandGlow.BlurAlpha(alpha, w, w, radius, BrandGlow.BlurPasses);
            double dstSum = 0.0;
            for (int i = 0; i < blurred.Length; i++) dstSum += blurred[i];

            double relErr = Math.Abs(dstSum - srcSum) / srcSum;
            Assert.True(relErr < 0.001, $"Blur alpha sum drifted: src={srcSum}, dst={dstSum}, relErr={relErr}");
        }

        [Fact]
        public void GlowPreservesScaledAlphaSumOnBigLogo()
        {
            var logo = LoadBigLogo();
            var raster = BrandRasterizer.Rasterize(logo, 46, samples: 3);
            var glow = BrandGlow.RenderFromRaster(raster, logo.GetGradient("frame"), isDark: true);

            long srcSum = 0;
            for (int i = 3; i < raster.Rgba.Length; i += 4) srcSum += raster.Rgba[i];
            long glowSum = 0;
            for (int i = 3; i < glow.Image.Rgba.Length; i += 4) glowSum += glow.Image.Rgba[i];

            double expectedSum = srcSum * glow.AlphaScale;
            double relErr = Math.Abs(glowSum - expectedSum) / expectedSum;
            Assert.True(relErr < 0.03, $"Glow byte alpha sum drifted: expected={expectedSum:F1}, got={glowSum}, relErr={relErr:P3}");
        }

        [Fact]
        public void GlowIsSymmetricAroundSymmetricShape()
        {
            const string svg = @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 64 64"">
  <circle cx=""32"" cy=""32"" r=""18"" fill=""#FFFFFF""/>
</svg>";
            var art = BrandArtwork.Parse(svg);
            var glow = BrandGlow.Render(art, 48, isDark: true, samples: 3);
            int w = glow.Image.Width;
            int h = glow.Image.Height;
            Assert.Equal(w, h);

            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte a = glow.Image.GetAlpha(x, y);
                Assert.Equal(a, glow.Image.GetAlpha(w - 1 - x, y));
                Assert.Equal(a, glow.Image.GetAlpha(x, h - 1 - y));
            }
        }

        [Fact]
        public void GlowNeverClipsPixelsOutsideBitmapBoundary()
        {
            var logo = LoadBigLogo();
            foreach (int size in new[] { 46, 69, 92 })
            {
                var glow = BrandGlow.Render(logo, size, isDark: true, samples: 3);
                int w = glow.Image.Width;
                int h = glow.Image.Height;
                Assert.Equal(size + 2 * glow.Padding, w);
                Assert.Equal(w, h);
                Assert.Equal(w * h * 4, glow.Image.Rgba.Length);

                for (int x = 0; x < w; x++)
                {
                    Assert.Equal(0, glow.Image.GetAlpha(x, 0));
                    Assert.Equal(0, glow.Image.GetAlpha(x, h - 1));
                }
                for (int y = 0; y < h; y++)
                {
                    Assert.Equal(0, glow.Image.GetAlpha(0, y));
                    Assert.Equal(0, glow.Image.GetAlpha(w - 1, y));
                }
            }
        }

        [Fact]
        public void GlowColorsMatchCyanOnLeftBlueAtCenterAndPurpleOnRight()
        {
            var logo = LoadBigLogo();
            var glow = BrandGlow.Render(logo, 92, isDark: true, samples: 3);
            int pad = glow.Padding;
            int midY = glow.Image.Height / 2;

            // Find outermost visible glow pixels on the left and right edges.
            int leftX = -1, rightX = -1;
            for (int x = 0; x < glow.Image.Width; x++)
            {
                if (glow.Image.GetAlpha(x, midY) > 0)
                {
                    if (leftX < 0) leftX = x;
                    rightX = x;
                }
            }
            Assert.True(leftX > 0 && leftX <= pad + 6, $"Unexpected left glow halo x={leftX}, pad={pad}");
            Assert.True(rightX >= pad + 92 - 6 && rightX < glow.Image.Width - 1, $"Unexpected right glow halo x={rightX}, pad={pad}");

            AssertRgbNear(0x48DBFA, glow.Image.GetRgb(leftX, midY), 10, "left glow cyan");
            AssertRgbNear(0x627FF3, glow.Image.GetRgb(glow.Image.Width / 2, midY), 6, "center glow blue");
            AssertRgbNear(0xAF6AF3, glow.Image.GetRgb(rightX, midY), 10, "right glow purple");
        }

        [Fact]
        public void BlurRadiusScalesWithLogoSizeInTargetRange()
        {
            int r46 = BrandGlow.ComputeRadius(46);
            int r69 = BrandGlow.ComputeRadius(69);
            int r92 = BrandGlow.ComputeRadius(92);
            int r256 = BrandGlow.ComputeRadius(256);

            Assert.True(r46 < r69 && r69 < r92 && r92 < r256,
                $"Expected strictly increasing blur radius: {r46}, {r69}, {r92}, {r256}");
            foreach (int sz in new[] { 46, 69, 92, 256 })
            {
                double ratio = BrandGlow.ComputeRadius(sz) / (double)sz;
                Assert.True(ratio >= 0.08 && ratio <= 0.105, $"Ratio for {sz}px was {ratio:P2}");
            }

            var logo = LoadBigLogo();
            var small = BrandGlow.Render(logo, 46, isDark: true);
            var large = BrandGlow.Render(logo, 92, isDark: true);
            Assert.True(large.BlurRadius > small.BlurRadius);
            Assert.True(large.Padding > small.Padding);
        }

        [Fact]
        public void DarkThemeGlowIsStrongerThanLightThemeWithinApprovedAlphaBands()
        {
            var logo = LoadBigLogo();
            var dark = BrandGlow.Render(logo, 46, isDark: true);
            var light = BrandGlow.Render(logo, 46, isDark: false);

            Assert.InRange(dark.AlphaScale, 0.35f, 0.45f);
            Assert.InRange(light.AlphaScale, 0.18f, 0.25f);

            byte maxDark = 0, maxLight = 0;
            for (int i = 3; i < dark.Image.Rgba.Length; i += 4)
            {
                if (dark.Image.Rgba[i] > maxDark) maxDark = dark.Image.Rgba[i];
                if (light.Image.Rgba[i] > maxLight) maxLight = light.Image.Rgba[i];
            }
            Assert.True(maxDark > maxLight && maxLight > 20, $"Expected dark ({maxDark}) > light ({maxLight}) > 20");
        }
    }
}
