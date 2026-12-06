using System;
using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class BrandArtworkTests
    {
        private static string ArtworkDir =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "App", "Artwork"));

        private static void AssertRgbNear(int expectedRgb, int actualRgb, int tolerance, string label)
        {
            int er = (expectedRgb >> 16) & 0xFF, eg = (expectedRgb >> 8) & 0xFF, eb = expectedRgb & 0xFF;
            int ar = (actualRgb >> 16) & 0xFF, ag = (actualRgb >> 8) & 0xFF, ab = actualRgb & 0xFF;
            Assert.True(Math.Abs(er - ar) <= tolerance && Math.Abs(eg - ag) <= tolerance && Math.Abs(eb - ab) <= tolerance,
                $"{label}: expected #{expectedRgb:X6} got #{actualRgb:X6} (tol={tolerance})");
        }

        [Fact]
        public void ParsesBigLogoSvgWithGradientsAndShapes()
        {
            var svgPath = Path.Combine(ArtworkDir, "logo-big.svg");
            Assert.True(File.Exists(svgPath), "Missing " + svgPath);
            var artwork = BrandArtwork.Parse(File.ReadAllText(svgPath));
            Assert.Equal(256f, artwork.ViewBoxSize);
            Assert.Equal(3, artwork.Gradients.Count);
            Assert.Equal(16, artwork.Shapes.Count);

            var frame = artwork.GetGradient("frame");
            Assert.NotNull(frame);
            Assert.Equal(0f, frame.X1);
            Assert.Equal(0f, frame.Y1);
            Assert.Equal(1f, frame.X2);
            Assert.Equal(0f, frame.Y2);
            Assert.Equal(3, frame.Stops.Count);
            Assert.Equal(0f, frame.Stops[0].Offset);
            Assert.Equal(0x48DBFA, frame.Stops[0].Rgb);
            Assert.Equal(0.5f, frame.Stops[1].Offset);
            Assert.Equal(0x627FF3, frame.Stops[1].Rgb);
            Assert.Equal(1f, frame.Stops[2].Offset);
            Assert.Equal(0xAF6AF3, frame.Stops[2].Rgb);

            Assert.NotNull(artwork.GetGradient("face"));
            Assert.NotNull(artwork.GetGradient("top"));
            Assert.Equal(BrandShapeKind.Path, artwork.Shapes[0].Kind);
            Assert.Equal("frame", artwork.Shapes[0].FillGradientId);
            Assert.Null(artwork.Shapes[0].FillRgb);
            Assert.Equal(BrandShapeKind.Circle, artwork.Shapes[3].Kind);
            Assert.Equal(5.5f, artwork.Shapes[3].Radius);
            Assert.Equal(0x75E1FA, artwork.Shapes[3].FillRgb);
        }

        [Fact]
        public void RasterizesHorizontalGradientMatchingStopsAtLeftMiddleAndRight()
        {
            const string svg = @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 256 256"">
  <defs>
    <linearGradient id=""frame"" x1=""0%"" y1=""0%"" x2=""100%"" y2=""0%"">
      <stop offset=""0%"" stop-color=""#48DBFA""/>
      <stop offset=""50%"" stop-color=""#627FF3""/>
      <stop offset=""100%"" stop-color=""#AF6AF3""/>
    </linearGradient>
  </defs>
  <path fill=""url(#frame)"" d=""M 20 80 H 236 V 176 H 20 Z""/>
</svg>";
            var artwork = BrandArtwork.Parse(svg);
            var raster = BrandRasterizer.Rasterize(artwork, 256, samples: 3);

            Assert.Equal(255, raster.GetAlpha(21, 128));
            Assert.Equal(255, raster.GetAlpha(128, 128));
            Assert.Equal(255, raster.GetAlpha(234, 128));
            Assert.Equal(0, raster.GetAlpha(5, 5));

            AssertRgbNear(0x48DBFA, raster.GetRgb(21, 128), 3, "left edge");
            AssertRgbNear(0x627FF3, raster.GetRgb(128, 128), 2, "middle");
            AssertRgbNear(0xAF6AF3, raster.GetRgb(234, 128), 3, "right edge");
        }

        [Fact]
        public void RasterizesBigLogoSvgAt256PxWithExpectedFrameGradientAndNonEmptyAlpha()
        {
            var svgPath = Path.Combine(ArtworkDir, "logo-big.svg");
            var artwork = BrandArtwork.Parse(File.ReadAllText(svgPath));
            var raster = BrandRasterizer.Rasterize(artwork, 256, samples: 3);

            Assert.Equal(256, raster.Width);
            Assert.Equal(256, raster.Height);
            Assert.Equal(256 * 256 * 4, raster.Rgba.Length);

            int opaqueCount = 0;
            for (int i = 3; i < raster.Rgba.Length; i += 4)
                if (raster.Rgba[i] > 0) opaqueCount++;
            Assert.True(opaqueCount > 20000, "Expected substantial non-empty alpha, got " + opaqueCount);
            Assert.Equal(0, raster.GetAlpha(0, 0));
            Assert.Equal(0, raster.GetAlpha(255, 255));

            // Exposed 'frame' border pixels on the top server slab (x in 23..233, y in 23..93):
            // left border x=24,y=60 (face starts at x=26); middle bottom border x=128,y=91 (face ends at y=90); right border x=231,y=60 (face ends at x=230).
            Assert.Equal(255, raster.GetAlpha(24, 60));
            Assert.Equal(255, raster.GetAlpha(128, 91));
            Assert.Equal(255, raster.GetAlpha(231, 60));
            AssertRgbNear(0x48DBFA, raster.GetRgb(24, 60), 4, "logo-big frame left");
            AssertRgbNear(0x627FF3, raster.GetRgb(128, 91), 3, "logo-big frame middle");
            AssertRgbNear(0xAF6AF3, raster.GetRgb(231, 60), 4, "logo-big frame right");

            // First LED circle at (53, 65) r=5.5 fill=#75E1FA.
            Assert.Equal(255, raster.GetAlpha(53, 65));
            AssertRgbNear(0x75E1FA, raster.GetRgb(53, 65), 1, "logo-big first LED");
        }

        [Fact]
        public void LightThemeAboutLogoLightensDarkFacesWhileKeepingFramesAndSvgUnchanged()
        {
            var svgPath = Path.Combine(ArtworkDir, "logo-big.svg");
            string svgText = File.ReadAllText(svgPath);
            Assert.Contains("#17223C", svgText, StringComparison.OrdinalIgnoreCase);
            var darkLogo = BrandArtwork.Parse(svgText);
            var lightLogo = darkLogo.WithLightThemeFaces();

            var origFace = darkLogo.GetGradient(BrandArtwork.FaceGradientId);
            var prevLightLogo = darkLogo.WithReplacedGradient(BrandArtwork.FaceGradientId,
                new BrandLinearGradient(origFace.Id, origFace.X1, origFace.Y1, origFace.X2, origFace.Y2,
                    new[]
                    {
                        new BrandGradientStop(0f, 0x8FA9DC),
                        new BrandGradientStop(0.5f, 0x9EB0E4),
                        new BrandGradientStop(1f, 0xB6B2EC)
                    }));

            var darkRaster = BrandRasterizer.Rasterize(darkLogo, 256, samples: 3);
            var lightRaster = BrandRasterizer.Rasterize(lightLogo, 256, samples: 3);
            var prevLightRaster = BrandRasterizer.Rasterize(prevLightLogo, 256, samples: 3);

            Assert.Equal(0x54729C, BrandArtwork.LightFaceStartRgb);
            Assert.Equal(0x5B6990, BrandArtwork.LightFaceMidRgb);
            Assert.Equal(0x766A9E, BrandArtwork.LightFaceEndRgb);

            // Dark slab face interiors (left, center, right on middle slab + centers of top/bottom slabs).
            // Light variant must sit strictly between the original dark face and the earlier overly-light variant.
            var facePoints = new[] { (35, 133), (128, 65), (128, 133), (128, 202), (215, 133) };
            foreach (var (x, y) in facePoints)
            {
                Assert.Equal(255, darkRaster.GetAlpha(x, y));
                Assert.Equal(255, lightRaster.GetAlpha(x, y));
                double darkLum = Luminance(darkRaster.GetRgb(x, y));
                double lightLum = Luminance(lightRaster.GetRgb(x, y));
                double prevLightLum = Luminance(prevLightRaster.GetRgb(x, y));
                Assert.True(darkLum < 0.08, $"Expected dark face at ({x},{y}) luminance < 0.08, got {darkLum:F3}");
                Assert.True(lightLum > darkLum + 0.05 && lightLum < prevLightLum - 0.05,
                    $"Expected light face at ({x},{y}) luminance strictly between dark ({darkLum:F3} + 0.05) and previous light ({prevLightLum:F3} - 0.05), got {lightLum:F3}");
            }
            AssertRgbNear(BrandArtwork.LightFaceStartRgb, lightRaster.GetRgb(30, 133), 6, "light face left");
            AssertRgbNear(BrandArtwork.LightFaceMidRgb, lightRaster.GetRgb(128, 133), 3, "light face mid");
            AssertRgbNear(BrandArtwork.LightFaceEndRgb, lightRaster.GetRgb(225, 133), 6, "light face right");

            // Gradient frames, top highlight, LED dots, and transparent corners must remain byte-for-byte identical.
            var unchangedPoints = new[] { (24, 60), (128, 91), (231, 60), (128, 30), (53, 65), (73, 133), (93, 202), (0, 0), (255, 255) };
            foreach (var (x, y) in unchangedPoints)
            {
                Assert.Equal(darkRaster.GetAlpha(x, y), lightRaster.GetAlpha(x, y));
                Assert.Equal(darkRaster.GetRgb(x, y), lightRaster.GetRgb(x, y));
            }

            // AboutPage must pass lightTheme: !theme.Dark so only the light theme gets lightened faces.
            string aboutPath = Path.GetFullPath(Path.Combine(ArtworkDir, "..", "Ui", "AboutPage.cs"));
            string aboutCode = File.ReadAllText(aboutPath);
            Assert.Contains("BrandIcons.DrawLogo(g, new RectangleF(logoX, logoY, logoSz, logoSz), lightTheme: !theme.Dark);", aboutCode, StringComparison.Ordinal);
        }

        [Fact]
        public void ParsesCircleWithGradientFill()
        {
            const string svg = @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 64 64"">
  <defs>
    <linearGradient id=""g"" x1=""0%"" y1=""0%"" x2=""100%"" y2=""0%"">
      <stop offset=""0%"" stop-color=""#00FF00""/>
      <stop offset=""100%"" stop-color=""#0000FF""/>
    </linearGradient>
  </defs>
  <circle cx=""32"" cy=""32"" r=""20"" fill=""url(#g)""/>
</svg>";
            var art = BrandArtwork.Parse(svg);
            Assert.Equal("g", art.Shapes[0].FillGradientId);
            var raster = BrandRasterizer.Rasterize(art, 64, samples: 3);
            AssertRgbNear(0x00FF00, raster.GetRgb(14, 32), 20, "circle left");
            AssertRgbNear(0x008080, raster.GetRgb(32, 32), 6, "circle mid");
            AssertRgbNear(0x0000FF, raster.GetRgb(50, 32), 20, "circle right");
        }

        [Theory]
        [InlineData("")]
        [InlineData("<linearGradient id='g'/>")]
        [InlineData("<linearGradient id='g' xlink:href='#base'/>")]
        [InlineData("<radialGradient id='g'><stop offset='0' stop-color='#f00'/></radialGradient>")]
        [InlineData("<linearGradient id='g'><stop stop-color='bogus'/></linearGradient>")]
        public void SkipsUnusableGradientFillAndStillRendersOtherShapes(string definition)
        {
            var svg = "<svg xmlns:xlink='http://www.w3.org/1999/xlink'><defs>" + definition
                + "</defs><rect width='64' height='64' fill='url(#g)'/>"
                + "<rect width='16' height='16' fill='#0f0'/></svg>";
            var raster = BrandRasterizer.Rasterize(BrandArtwork.Parse(svg), 16);
            Assert.Equal(0x00FF00, raster.GetRgb(2, 2));
            Assert.Equal(0, raster.GetAlpha(8, 8));
        }

        [Theory]
        [InlineData("gradientUnits='userSpaceOnUse' x2='64'", "offset='0'")]
        [InlineData("xlink:href='#base'", "offset='0'")]
        [InlineData("x2='bogus'", "offset='0'")]
        [InlineData("y1='1e999'", "offset='0'")]
        [InlineData("x2='3e38'", "offset='0'")]
        [InlineData("", "offset='bogus'")]
        [InlineData("", "offset='NaN'")]
        [InlineData("", "offset='1e999'")]
        [InlineData("", "offset='0' stop-opacity='bogus'")]
        [InlineData("", "offset='0' stop-opacity='0.5'")]
        [InlineData("", "offset='1'")]
        public void MalformedOrUnsupportedGradientUsesFirstStopColour(string gradient, string stop)
        {
            var svg = $"<svg xmlns:xlink='http://www.w3.org/1999/xlink'><defs><linearGradient id='g' {gradient}>"
                + $"<stop {stop} stop-color='#f00'/><stop offset='1' stop-color='#00f'/></linearGradient></defs>"
                + "<rect width='64' height='64' fill='url(#g)'/></svg>";
            var raster = BrandRasterizer.Rasterize(BrandArtwork.Parse(svg), 16);
            Assert.Equal(255, raster.GetAlpha(14, 8));
            Assert.Equal(0xFF0000, raster.GetRgb(14, 8));
        }

        [Theory]
        [InlineData("<svg><broken")]
        [InlineData("<svg><rect width='not-a-number'/></svg>")]
        public void LoadOrPlaceholderFallsBackForCorruptSvg(string svg)
        {
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svg));
            Assert.Equal(BrandArtwork.Parse(BrandArtwork.PlaceholderSvg).Shapes.Count,
                BrandArtwork.LoadOrPlaceholder(stream).Shapes.Count);
        }

        [Fact]
        public void LoadOrPlaceholderFallsBackForUnreadableStream()
        {
            using var stream = new MemoryStream();
            stream.Close();
            Assert.Equal(5, BrandArtwork.LoadOrPlaceholder(stream).Shapes.Count);
        }

        [Fact]
        public void ParsesPluggablePathDataWithAbsoluteAndRelativeCommands()
        {
            const string svg = @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 64 64"">
  <path d=""M10 10 L50 10 h4 v20 c0 5 -5 10 -10 10 q-10 0 -20 -5 Z"" fill=""#2563EB"" stroke=""#fff"" stroke-width=""2""/>
</svg>";
            var artwork = BrandArtwork.Parse(svg);
            Assert.Single(artwork.Shapes);
            var shape = artwork.Shapes[0];
            Assert.Equal(BrandShapeKind.Path, shape.Kind);
            Assert.Equal(0x2563EB, shape.FillRgb);
            Assert.Equal(0xFFFFFF, shape.StrokeRgb);
            Assert.Equal(2f, shape.StrokeWidth);
            Assert.Equal(7, shape.Commands.Count);
            Assert.Equal(PathCommandKind.MoveTo, shape.Commands[0].Kind);
            Assert.Equal(PathCommandKind.LineTo, shape.Commands[2].Kind);
            Assert.Equal(54f, shape.Commands[2].Values[0]);
            Assert.Equal(PathCommandKind.CubicTo, shape.Commands[4].Kind);
            Assert.Equal(PathCommandKind.QuadTo, shape.Commands[5].Kind);
            Assert.Equal(PathCommandKind.Close, shape.Commands[6].Kind);
        }

        [Fact]
        public void LoadOrPlaceholderFallsBackWhenStreamIsNull()
        {
            var fallback = BrandArtwork.LoadOrPlaceholder(null);
            Assert.Equal(5, fallback.Shapes.Count);
        }

        [Theory]
        [InlineData("0 0 24 48")]
        [InlineData("5 0 64 64")]
        [InlineData("0 0 0 0")]
        [InlineData("bogus")]
        public void RejectsUnsupportedViewBox(string badViewBox)
        {
            string svg = $@"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""{badViewBox}""><rect x=""0"" y=""0"" width=""10"" height=""10"" fill=""#000""/></svg>";
            Assert.Throws<FormatException>(() => BrandArtwork.Parse(svg));
        }

        [Fact]
        public void TrayRastersHaveTransparentBackgroundAndContrastOnBothTaskbars()
        {
            var trayDir = Path.Combine(ArtworkDir, "tray");
            Assert.Equal(8, Directory.GetFiles(trayDir, "tray3_*.svg").Length);
            foreach (int size in new[] { 16, 20, 24, 32 })
            {
                var template = BrandArtwork.Parse(File.ReadAllText(Path.Combine(trayDir, $"tray3_run_{size}.svg")));
                foreach (TrayState state in Enum.GetValues(typeof(TrayState)))
                {
                    string templateName = TrayStatus.TemplateResourceName(state, size);
                    if (state == TrayState.Idle)
                    {
                        Assert.Equal(TrayStatus.NoStateResourceName(size), templateName);
                        Assert.Null(TrayStatus.BarColorRgb(state));
                        var noState = BrandArtwork.Parse(File.ReadAllText(Path.Combine(trayDir, $"tray3_none_{size}.svg")));
                        Verify(noState, size, new[] { 0x0099B4, 0x4F8CE4, 0x8B5CF6 });
                    }
                    else
                    {
                        Assert.Equal(TrayStatus.StateTemplateResourceName(size), templateName);
                        int bar = TrayStatus.BarColorRgb(state).Value;
                        Verify(template.WithRecoloredFill(TrayStatus.RunningBarRgb, bar), size, new[] { bar, bar, bar });
                    }
                }
            }
        }

        private static void Verify(BrandArtwork artwork, int size, int[] colors)
        {
            Assert.Equal(3, artwork.Shapes.Count);
            var raster = BrandRasterizer.Rasterize(artwork, size, samples: 1);
            foreach (int x in new[] { 0, size - 1 })
                for (int y = 0; y < size; y++) Assert.Equal(0, raster.GetAlpha(x, y));
            var rows = new[] { size / 5, size * 9 / 20, size * 7 / 10 };
            for (int bar = 0; bar < rows.Length; bar++)
            {
                foreach (int taskbar in new[] { 0xF3F3F3, 0x202020 })
                {
                    Assert.Equal(taskbar, Composite(raster, 0, rows[bar], taskbar));
                    int pixel = Composite(raster, size / 2, rows[bar], taskbar);
                    Assert.Equal(255, raster.GetAlpha(size / 2, rows[bar]));
                    Assert.Equal(colors[bar], pixel);
                    double rgb = Luminance(pixel), bg = Luminance(taskbar);
                    Assert.True((Math.Max(rgb, bg) + 0.05) / (Math.Min(rgb, bg) + 0.05) >= 3,
                        $"Bar #{pixel:X6} lacks 3:1 contrast on #{taskbar:X6}");
                }
            }
        }

        private static int Composite(RasterImage frame, int x, int y, int bg)
        {
            int rgb = frame.GetRgb(x, y), alpha = frame.GetAlpha(x, y);
            int Channel(int shift) => ((((rgb >> shift) & 255) * alpha + ((bg >> shift) & 255) * (255 - alpha)) / 255) << shift;
            return Channel(16) | Channel(8) | Channel(0);
        }

        private static double Luminance(int rgb)
        {
            double Linear(int shift)
            {
                double s = ((rgb >> shift) & 255) / 255.0;
                return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
            }
            return .2126 * Linear(16) + .7152 * Linear(8) + .0722 * Linear(0);
        }
    }
}
