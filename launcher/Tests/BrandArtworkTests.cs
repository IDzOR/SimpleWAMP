using System;
using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class BrandArtworkTests
    {
        [Fact]
        public void ParsesRealAppSvgFromArtworkFolder()
        {
            var svgPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "App", "Artwork", "app.svg"));
            Assert.True(File.Exists(svgPath), "Missing " + svgPath);
            var artwork = BrandArtwork.Parse(File.ReadAllText(svgPath));
            Assert.Equal(5, artwork.Shapes.Count);
            Assert.Equal(BrandShapeKind.RoundRect, artwork.Shapes[0].Kind);
            Assert.Equal(0x1C3155, artwork.Shapes[0].FillRgb);
            Assert.Equal(BrandShapeKind.Circle, artwork.Shapes[3].Kind);
            Assert.Equal(2.5f, artwork.Shapes[3].Radius);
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

        [Fact]
        public void RejectsUnsupportedViewBox()
        {
            const string svg = @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 24 24""><rect x=""0"" y=""0"" width=""24"" height=""24"" fill=""#000""/></svg>";
            Assert.Throws<FormatException>(() => BrandArtwork.Parse(svg));
        }

        [Fact]
        public void ParsesAll8EmbeddedUniform3BarTraySvgsAndRecolorsAll5States()
        {
            var trayDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "App", "Artwork", "tray"));
            Assert.True(Directory.Exists(trayDir), "Missing " + trayDir);

            var files = Directory.GetFiles(trayDir, "tray3_*.svg");
            Assert.Equal(8, files.Length);

            foreach (int size in new[] { 16, 20, 24, 32 })
            {
                var runPath = Path.Combine(trayDir, $"tray3_run_{size}.svg");
                var nonePath = Path.Combine(trayDir, $"tray3_none_{size}.svg");
                Assert.True(File.Exists(runPath), "Missing " + runPath);
                Assert.True(File.Exists(nonePath), "Missing " + nonePath);

                var template = BrandArtwork.Parse(File.ReadAllText(runPath));
                Assert.Equal(4, template.Shapes.Count); // 1 dark tile + 3 full bars
                Assert.Equal(BrandShapeKind.Path, template.Shapes[0].Kind);
                Assert.Equal(TrayStatus.TileRgb, template.Shapes[0].FillRgb);
                for (int i = 1; i < 4; i++) Assert.Equal(TrayStatus.RunningBarRgb, template.Shapes[i].FillRgb);

                foreach (TrayState state in Enum.GetValues(typeof(TrayState)))
                {
                    int expectedBar = TrayStatus.BarColorRgb(state);
                    var colored = template.WithRecoloredFill(TrayStatus.RunningBarRgb, expectedBar);
                    Assert.Equal(4, colored.Shapes.Count);
                    Assert.Equal(TrayStatus.TileRgb, colored.Shapes[0].FillRgb);
                    for (int i = 1; i < 4; i++) Assert.Equal(expectedBar, colored.Shapes[i].FillRgb);
                }

                var noState = BrandArtwork.Parse(File.ReadAllText(nonePath));
                Assert.Equal(4, noState.Shapes.Count);
                Assert.Equal(TrayStatus.TileRgb, noState.Shapes[0].FillRgb);
                Assert.Equal(0x22D3EE, noState.Shapes[1].FillRgb);
                Assert.Equal(0x5E9BF3, noState.Shapes[2].FillRgb);
                Assert.Equal(0x8B5CF6, noState.Shapes[3].FillRgb);
            }
        }
    }
}
