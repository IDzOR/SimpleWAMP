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
    }
}
