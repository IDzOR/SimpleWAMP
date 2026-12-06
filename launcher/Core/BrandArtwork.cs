using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace SimpleWamp.Core
{
    public enum BrandShapeKind { RoundRect, Circle, Path }
    public enum PathCommandKind { MoveTo, LineTo, CubicTo, QuadTo, Close }

    public sealed class PathCommand
    {
        public PathCommandKind Kind { get; }
        public float[] Values { get; }

        public PathCommand(PathCommandKind kind, params float[] values)
        {
            Kind = kind;
            Values = values ?? Array.Empty<float>();
        }
    }

    public sealed class BrandShape
    {
        public BrandShapeKind Kind { get; }
        public float X { get; }
        public float Y { get; }
        public float Width { get; }
        public float Height { get; }
        public float Radius { get; }
        public int? FillRgb { get; }
        public int? StrokeRgb { get; }
        public float StrokeWidth { get; }
        public IReadOnlyList<PathCommand> Commands { get; }

        public BrandShape(BrandShapeKind kind, float x, float y, float width, float height, float radius,
            int? fillRgb, int? strokeRgb, float strokeWidth, IReadOnlyList<PathCommand> commands)
        {
            Kind = kind;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Radius = radius;
            FillRgb = fillRgb;
            StrokeRgb = strokeRgb;
            StrokeWidth = strokeWidth;
            Commands = commands ?? Array.Empty<PathCommand>();
        }
    }

    // Pure portable parser for the single pluggable 64x64 brand SVG (launcher/App/Artwork/app.svg).
    // Replacing the logo requires editing ONLY app.svg (and running Artwork/generate.py for app.ico).
    public sealed class BrandArtwork
    {
        public const float ViewBoxSize = 64f;
        public const int BadgeRingRgb = 0x1C3155;
        public const int BadgeRunningRgb = 0x38CE88;
        public const int BadgeStoppedRgb = 0xF56B75;
        public const int BadgeTransitionRgb = 0xF2BF57;

        public const string PlaceholderSvg = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""64"" height=""64"" viewBox=""0 0 64 64"">
  <rect x=""3"" y=""3"" width=""58"" height=""58"" rx=""13"" fill=""#1c3155""/>
  <rect x=""13"" y=""16"" width=""38"" height=""13"" rx=""4"" fill=""#e6f1ff""/>
  <rect x=""13"" y=""35"" width=""38"" height=""13"" rx=""4"" fill=""#91bcff""/>
  <circle cx=""21"" cy=""22.5"" r=""2.5"" fill=""#234a84""/>
  <circle cx=""21"" cy=""41.5"" r=""2.5"" fill=""#234a84""/>
</svg>";

        public IReadOnlyList<BrandShape> Shapes { get; }

        private BrandArtwork(IReadOnlyList<BrandShape> shapes) => Shapes = shapes;

        public BrandArtwork WithRecoloredFill(int fromRgb, int toRgb)
        {
            if (fromRgb == toRgb) return this;
            var list = new List<BrandShape>(Shapes.Count);
            foreach (var s in Shapes)
            {
                int? nextFill = s.FillRgb == fromRgb ? toRgb : s.FillRgb;
                list.Add(new BrandShape(s.Kind, s.X, s.Y, s.Width, s.Height, s.Radius, nextFill, s.StrokeRgb, s.StrokeWidth, s.Commands));
            }
            return new BrandArtwork(list);
        }

        public static BrandArtwork Parse(string svgText)
        {
            if (string.IsNullOrWhiteSpace(svgText)) throw new FormatException("Empty brand SVG.");
            var doc = XDocument.Parse(svgText);
            var root = doc.Root;
            if (root == null || root.Name.LocalName != "svg")
                throw new FormatException("Brand artwork root must be <svg>.");
            var viewBox = (string)root.Attribute("viewBox") ?? "0 0 64 64";
            if (!string.Equals(viewBox.Trim(), "0 0 64 64", StringComparison.Ordinal))
                throw new FormatException("Brand artwork viewBox must be '0 0 64 64'.");

            var shapes = new List<BrandShape>();
            foreach (var el in root.Elements())
            {
                string tag = el.Name.LocalName;
                if (tag == "title" || tag == "desc") continue;
                int? fill = ParseColor((string)el.Attribute("fill"));
                int? stroke = ParseColor((string)el.Attribute("stroke"));
                float strokeWidth = ParseFloat((string)el.Attribute("stroke-width"), stroke.HasValue ? 1f : 0f);

                if (tag == "rect")
                {
                    float x = ParseFloat((string)el.Attribute("x"), 0f);
                    float y = ParseFloat((string)el.Attribute("y"), 0f);
                    float w = ParseFloat((string)el.Attribute("width"), 0f);
                    float h = ParseFloat((string)el.Attribute("height"), 0f);
                    float rx = ParseFloat((string)el.Attribute("rx"), 0f);
                    shapes.Add(new BrandShape(BrandShapeKind.RoundRect, x, y, w, h, rx, fill, stroke, strokeWidth, null));
                }
                else if (tag == "circle")
                {
                    float cx = ParseFloat((string)el.Attribute("cx"), 0f);
                    float cy = ParseFloat((string)el.Attribute("cy"), 0f);
                    float r = ParseFloat((string)el.Attribute("r"), 0f);
                    shapes.Add(new BrandShape(BrandShapeKind.Circle, cx, cy, r * 2f, r * 2f, r, fill, stroke, strokeWidth, null));
                }
                else if (tag == "path")
                {
                    string d = (string)el.Attribute("d") ?? string.Empty;
                    shapes.Add(new BrandShape(BrandShapeKind.Path, 0f, 0f, 0f, 0f, 0f, fill, stroke, strokeWidth, ParsePathData(d)));
                }
                else
                {
                    throw new FormatException("Unsupported brand SVG element: " + tag);
                }
            }
            if (shapes.Count == 0) throw new FormatException("Brand artwork contains no shapes.");
            return new BrandArtwork(shapes);
        }

        public static BrandArtwork LoadOrPlaceholder(Stream stream)
        {
            if (stream != null)
            {
                using (var reader = new StreamReader(stream))
                    return Parse(reader.ReadToEnd());
            }
            return Parse(PlaceholderSvg);
        }

        public static IReadOnlyList<PathCommand> ParsePathData(string d)
        {
            var tokens = TokenizePath(d ?? string.Empty);
            var commands = new List<PathCommand>();
            int i = 0;
            char cmd = '\0';
            float cx = 0f, cy = 0f, sx = 0f, sy = 0f;

            float NextFloat()
            {
                if (i >= tokens.Count) throw new FormatException("Unexpected end of SVG path data.");
                return float.Parse(tokens[i++], CultureInfo.InvariantCulture);
            }

            while (i < tokens.Count)
            {
                if (tokens[i].Length == 1 && char.IsLetter(tokens[i][0]))
                    cmd = tokens[i++][0];
                else if (cmd == '\0')
                    throw new FormatException("SVG path must start with a command letter.");

                bool rel = char.IsLower(cmd);
                char upper = char.ToUpperInvariant(cmd);
                switch (upper)
                {
                    case 'M':
                    {
                        float x = NextFloat(), y = NextFloat();
                        if (rel) { x += cx; y += cy; }
                        cx = sx = x; cy = sy = y;
                        commands.Add(new PathCommand(PathCommandKind.MoveTo, x, y));
                        cmd = rel ? 'l' : 'L'; // Subsequent coordinate pairs are implicit LineTo.
                        break;
                    }
                    case 'L':
                    {
                        float x = NextFloat(), y = NextFloat();
                        if (rel) { x += cx; y += cy; }
                        cx = x; cy = y;
                        commands.Add(new PathCommand(PathCommandKind.LineTo, x, y));
                        break;
                    }
                    case 'H':
                    {
                        float x = NextFloat();
                        if (rel) x += cx;
                        cx = x;
                        commands.Add(new PathCommand(PathCommandKind.LineTo, cx, cy));
                        break;
                    }
                    case 'V':
                    {
                        float y = NextFloat();
                        if (rel) y += cy;
                        cy = y;
                        commands.Add(new PathCommand(PathCommandKind.LineTo, cx, cy));
                        break;
                    }
                    case 'C':
                    {
                        float x1 = NextFloat(), y1 = NextFloat(), x2 = NextFloat(), y2 = NextFloat(), x = NextFloat(), y = NextFloat();
                        if (rel) { x1 += cx; y1 += cy; x2 += cx; y2 += cy; x += cx; y += cy; }
                        cx = x; cy = y;
                        commands.Add(new PathCommand(PathCommandKind.CubicTo, x1, y1, x2, y2, x, y));
                        break;
                    }
                    case 'Q':
                    {
                        float x1 = NextFloat(), y1 = NextFloat(), x = NextFloat(), y = NextFloat();
                        if (rel) { x1 += cx; y1 += cy; x += cx; y += cy; }
                        cx = x; cy = y;
                        commands.Add(new PathCommand(PathCommandKind.QuadTo, x1, y1, x, y));
                        break;
                    }
                    case 'Z':
                        cx = sx; cy = sy;
                        commands.Add(new PathCommand(PathCommandKind.Close));
                        cmd = '\0';
                        break;
                    default:
                        throw new FormatException("Unsupported SVG path command: " + cmd);
                }
            }
            return commands;
        }

        private static List<string> TokenizePath(string d)
        {
            var list = new List<string>();
            int i = 0, n = d.Length;
            while (i < n)
            {
                char c = d[i];
                if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
                if (char.IsLetter(c))
                {
                    list.Add(c.ToString());
                    i++;
                    continue;
                }
                int start = i;
                if (c == '+' || c == '-') i++;
                bool dot = false;
                while (i < n)
                {
                    char ch = d[i];
                    if (char.IsDigit(ch)) { i++; continue; }
                    if (ch == '.' && !dot) { dot = true; i++; continue; }
                    break;
                }
                if (i == start) throw new FormatException("Invalid character in SVG path: " + c);
                list.Add(d.Substring(start, i - start));
            }
            return list;
        }

        private static int? ParseColor(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "none", StringComparison.OrdinalIgnoreCase))
                return null;
            var hex = raw.Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal)) hex = hex.Substring(1);
            if (hex.Length == 3)
                hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
                throw new FormatException("Unsupported brand color: " + raw);
            return rgb;
        }

        private static float ParseFloat(string raw, float fallback) =>
            string.IsNullOrWhiteSpace(raw) ? fallback : float.Parse(raw.Trim(), CultureInfo.InvariantCulture);
    }
}
