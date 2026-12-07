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

    public readonly struct BrandGradientStop
    {
        public float Offset { get; }
        public int Rgb { get; }

        public BrandGradientStop(float offset, int rgb)
        {
            Offset = offset < 0f ? 0f : (offset > 1f ? 1f : offset);
            Rgb = rgb & 0xFFFFFF;
        }
    }

    public sealed class BrandLinearGradient
    {
        public string Id { get; }
        public float X1 { get; }
        public float Y1 { get; }
        public float X2 { get; }
        public float Y2 { get; }
        public IReadOnlyList<BrandGradientStop> Stops { get; }

        public BrandLinearGradient(string id, float x1, float y1, float x2, float y2, IReadOnlyList<BrandGradientStop> stops)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Gradient id is required.", nameof(id));
            if (stops == null || stops.Count == 0) throw new ArgumentException("Gradient requires at least one stop.", nameof(stops));
            Id = id;
            X1 = x1;
            Y1 = y1;
            X2 = x2;
            Y2 = y2;
            Stops = stops;
        }

        public int SampleRgb(float t)
        {
            if (t <= Stops[0].Offset) return Stops[0].Rgb;
            int last = Stops.Count - 1;
            if (t >= Stops[last].Offset) return Stops[last].Rgb;
            for (int i = 0; i < last; i++)
            {
                var a = Stops[i];
                var b = Stops[i + 1];
                if (t <= b.Offset)
                {
                    float span = b.Offset - a.Offset;
                    float f = span > 1e-6f ? (t - a.Offset) / span : 0f;
                    int r = LerpByte((a.Rgb >> 16) & 0xFF, (b.Rgb >> 16) & 0xFF, f);
                    int g = LerpByte((a.Rgb >> 8) & 0xFF, (b.Rgb >> 8) & 0xFF, f);
                    int bl = LerpByte(a.Rgb & 0xFF, b.Rgb & 0xFF, f);
                    return (r << 16) | (g << 8) | bl;
                }
            }
            return Stops[last].Rgb;
        }

        // Samples objectBoundingBox linearGradient at (x, y) within shape bounds (minX, minY, width, height).
        public int SampleAt(float x, float y, float minX, float minY, float width, float height)
        {
            float nx = width > 1e-6f ? (x - minX) / width : 0f;
            float ny = height > 1e-6f ? (y - minY) / height : 0f;
            float dx = X2 - X1;
            float dy = Y2 - Y1;
            float lenSq = dx * dx + dy * dy;
            float t = lenSq > 1e-6f ? ((nx - X1) * dx + (ny - Y1) * dy) / lenSq : 0f;
            return SampleRgb(t);
        }

        private static int LerpByte(int a, int b, float f)
        {
            int v = (int)Math.Round(a + (b - a) * f);
            return v < 0 ? 0 : (v > 255 ? 255 : v);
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
        public string FillGradientId { get; }
        public int? StrokeRgb { get; }
        public float StrokeWidth { get; }
        public IReadOnlyList<PathCommand> Commands { get; }

        public BrandShape(BrandShapeKind kind, float x, float y, float width, float height, float radius,
            int? fillRgb, int? strokeRgb, float strokeWidth, IReadOnlyList<PathCommand> commands, string fillGradientId = null)
        {
            Kind = kind;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Radius = radius;
            FillRgb = fillRgb;
            FillGradientId = fillGradientId;
            StrokeRgb = strokeRgb;
            StrokeWidth = strokeWidth;
            Commands = commands ?? Array.Empty<PathCommand>();
        }
    }

    // Pure portable parser for SimpleWAMP brand SVGs (logo-big.svg 256x256 and tray 64x64 pixel-grid templates).
    // Supports <defs>/<linearGradient> (objectBoundingBox), <rect>, <circle>, and <path d="..."> with zero external deps.
    public sealed class BrandArtwork
    {
        public const float DefaultViewBoxSize = 64f;
        public const int BadgeRingRgb = 0x1C3155;
        public const int BadgeRunningRgb = 0x38CE88;
        public const int BadgeStoppedRgb = 0xF56B75;
        public const int BadgeTransitionRgb = 0xF2BF57;
        public const string FaceGradientId = "face";
        public const int LightFaceStartRgb = 0x193B5B;
        public const int LightFaceMidRgb = 0x344365;
        public const int LightFaceEndRgb = 0x35234F;

        public const string PlaceholderSvg = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""64"" height=""64"" viewBox=""0 0 64 64"">
  <rect x=""3"" y=""3"" width=""58"" height=""58"" rx=""13"" fill=""#1c3155""/>
  <rect x=""13"" y=""16"" width=""38"" height=""13"" rx=""4"" fill=""#e6f1ff""/>
  <rect x=""13"" y=""35"" width=""38"" height=""13"" rx=""4"" fill=""#91bcff""/>
  <circle cx=""21"" cy=""22.5"" r=""2.5"" fill=""#234a84""/>
  <circle cx=""21"" cy=""41.5"" r=""2.5"" fill=""#234a84""/>
</svg>";

        public float ViewBoxSize { get; }
        public IReadOnlyList<BrandShape> Shapes { get; }
        public IReadOnlyDictionary<string, BrandLinearGradient> Gradients { get; }

        private BrandArtwork(float viewBoxSize, IReadOnlyList<BrandShape> shapes, IReadOnlyDictionary<string, BrandLinearGradient> gradients)
        {
            ViewBoxSize = viewBoxSize;
            Shapes = shapes;
            Gradients = gradients;
        }

        public BrandLinearGradient GetGradient(string id) =>
            !string.IsNullOrEmpty(id) && Gradients.TryGetValue(id, out var g) ? g : null;

        public BrandArtwork WithRecoloredFill(int fromRgb, int toRgb)
        {
            if (fromRgb == toRgb) return this;
            var list = new List<BrandShape>(Shapes.Count);
            foreach (var s in Shapes)
            {
                int? nextFill = s.FillRgb == fromRgb ? toRgb : s.FillRgb;
                list.Add(new BrandShape(s.Kind, s.X, s.Y, s.Width, s.Height, s.Radius, nextFill, s.StrokeRgb, s.StrokeWidth, s.Commands, s.FillGradientId));
            }
            return new BrandArtwork(ViewBoxSize, list, Gradients);
        }

        public BrandArtwork WithReplacedGradient(string id, BrandLinearGradient replacement)
        {
            if (string.IsNullOrEmpty(id) || replacement == null || !Gradients.ContainsKey(id)) return this;
            var next = new Dictionary<string, BrandLinearGradient>(StringComparer.Ordinal);
            foreach (var kv in Gradients) next[kv.Key] = kv.Value;
            next[id] = replacement;
            return new BrandArtwork(ViewBoxSize, Shapes, next);
        }

        // Light-theme About-page variant: keeps the dark slab edge colours (#193B5B, #35234F)
        // and lifts the middle stop to #344365 while keeping frames, top highlight, and LED dots untouched.
        public BrandArtwork WithLightThemeFaces()
        {
            var face = GetGradient(FaceGradientId);
            if (face == null) return this;
            var lightFace = new BrandLinearGradient(face.Id, face.X1, face.Y1, face.X2, face.Y2,
                new[]
                {
                    new BrandGradientStop(0f, LightFaceStartRgb),
                    new BrandGradientStop(0.5f, LightFaceMidRgb),
                    new BrandGradientStop(1f, LightFaceEndRgb)
                });
            return WithReplacedGradient(FaceGradientId, lightFace);
        }

        public static BrandArtwork Parse(string svgText)
        {
            if (string.IsNullOrWhiteSpace(svgText)) throw new FormatException("Empty brand SVG.");
            var doc = XDocument.Parse(svgText);
            var root = doc.Root;
            if (root == null || root.Name.LocalName != "svg")
                throw new FormatException("Brand artwork root must be <svg>.");

            float viewBoxSize = ParseSquareViewBox((string)root.Attribute("viewBox") ?? "0 0 64 64");
            var gradients = new Dictionary<string, BrandLinearGradient>(StringComparer.Ordinal);
            var shapes = new List<BrandShape>();

            // Collect definitions first so even forward references resolve.
            foreach (var el in root.Elements())
            {
                if (el.Name.LocalName == "defs")
                {
                    foreach (var definition in el.Elements()) ParseGradient(definition, gradients);
                }
                else ParseGradient(el, gradients);
            }
            foreach (var el in root.Elements())
            {
                string tag = el.Name.LocalName;
                if (tag == "title" || tag == "desc" || tag == "defs" || tag == "linearGradient" || tag == "radialGradient") continue;

                ParseFill((string)el.Attribute("fill"), gradients, out int? fill, out string fillGradientId);
                int? stroke = ParseColor((string)el.Attribute("stroke"));
                float strokeWidth = ParseFloat((string)el.Attribute("stroke-width"), stroke.HasValue ? 1f : 0f);

                if (tag == "rect")
                {
                    float x = ParseFloat((string)el.Attribute("x"), 0f);
                    float y = ParseFloat((string)el.Attribute("y"), 0f);
                    float w = ParseFloat((string)el.Attribute("width"), 0f);
                    float h = ParseFloat((string)el.Attribute("height"), 0f);
                    float rx = ParseFloat((string)el.Attribute("rx"), 0f);
                    shapes.Add(new BrandShape(BrandShapeKind.RoundRect, x, y, w, h, rx, fill, stroke, strokeWidth, null, fillGradientId));
                }
                else if (tag == "circle")
                {
                    float cx = ParseFloat((string)el.Attribute("cx"), 0f);
                    float cy = ParseFloat((string)el.Attribute("cy"), 0f);
                    float r = ParseFloat((string)el.Attribute("r"), 0f);
                    shapes.Add(new BrandShape(BrandShapeKind.Circle, cx, cy, r * 2f, r * 2f, r, fill, stroke, strokeWidth, null, fillGradientId));
                }
                else if (tag == "path")
                {
                    string d = (string)el.Attribute("d") ?? string.Empty;
                    shapes.Add(new BrandShape(BrandShapeKind.Path, 0f, 0f, 0f, 0f, 0f, fill, stroke, strokeWidth, ParsePathData(d), fillGradientId));
                }
                else
                {
                    throw new FormatException("Unsupported brand SVG element: " + tag);
                }
            }
            if (shapes.Count == 0) throw new FormatException("Brand artwork contains no shapes.");
            return new BrandArtwork(viewBoxSize, shapes, gradients);
        }

        public static BrandArtwork LoadOrPlaceholder(Stream stream)
        {
            if (stream != null)
            {
                try
                {
                    using (stream)
                    using (var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true),
                        detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true))
                        return Parse(reader.ReadToEnd());
                }
                catch (Exception)
                {
                    // Artwork is optional: read, decode, parse or dispose failures must not break startup.
                }
            }
            return Parse(PlaceholderSvg);
        }

        private static float ParseSquareViewBox(string raw)
        {
            var parts = (raw ?? string.Empty).Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4)
                throw new FormatException("Brand artwork viewBox must have 4 numbers: " + raw);
            float minX = float.Parse(parts[0], CultureInfo.InvariantCulture);
            float minY = float.Parse(parts[1], CultureInfo.InvariantCulture);
            float w = float.Parse(parts[2], CultureInfo.InvariantCulture);
            float h = float.Parse(parts[3], CultureInfo.InvariantCulture);
            if (Math.Abs(minX) > 1e-4f || Math.Abs(minY) > 1e-4f || w <= 0f || Math.Abs(w - h) > 1e-4f)
                throw new FormatException("Brand artwork viewBox must be a positive square starting at 0 0: " + raw);
            return w;
        }

        private static void ParseGradient(XElement element, Dictionary<string, BrandLinearGradient> gradients)
        {
            if (element.Name.LocalName != "linearGradient") return;
            string id = ((string)element.Attribute("id"))?.Trim();
            if (string.IsNullOrEmpty(id)) return;

            // Unsupported units (including userSpaceOnUse), inheritance, opacity and malformed
            // stops/coordinates use the first usable stop in document order as a solid colour.
            // With no usable stop, references to this gradient have no fill.
            string units = ((string)element.Attribute("gradientUnits") ?? "objectBoundingBox").Trim();
            bool supported = units == "objectBoundingBox"
                && element.Attribute("gradientTransform") == null
                && ((string)element.Attribute("spreadMethod") ?? "pad") == "pad"
                && element.Attribute("href") == null
                && element.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink")) == null;
            supported &= TryParseFraction((string)element.Attribute("x1"), 0f, out float x1) && x1 >= 0f && x1 <= 1f;
            supported &= TryParseFraction((string)element.Attribute("y1"), 0f, out float y1) && y1 >= 0f && y1 <= 1f;
            supported &= TryParseFraction((string)element.Attribute("x2"), 1f, out float x2) && x2 >= 0f && x2 <= 1f;
            supported &= TryParseFraction((string)element.Attribute("y2"), 0f, out float y2) && y2 >= 0f && y2 <= 1f;

            var stops = new List<BrandGradientStop>();
            foreach (var stop in element.Elements())
            {
                if (stop.Name.LocalName != "stop") continue;
                if (!TryParseColor((string)stop.Attribute("stop-color"), out int? rgb) || !rgb.HasValue)
                {
                    supported = false;
                    continue;
                }
                supported &= TryParseFraction((string)stop.Attribute("offset"), 0f, out float offset);
                supported &= TryParseFraction((string)stop.Attribute("stop-opacity"), 1f, out float opacity)
                    && opacity == 1f && stop.Attribute("style") == null;
                stops.Add(new BrandGradientStop(offset, rgb.Value));
            }
            if (stops.Count == 0) return;

            var solid = new BrandGradientStop(0f, stops[0].Rgb);
            if (supported)
            {
                stops.Sort((a, b) => a.Offset.CompareTo(b.Offset));
                // Repeated offsets are hard edges, which the app's GDI+ blend does not model.
                for (int i = 1; i < stops.Count; i++)
                    if (stops[i - 1].Offset == stops[i].Offset) { supported = false; break; }
            }
            gradients[id] = supported
                ? new BrandLinearGradient(id, x1, y1, x2, y2, stops)
                : new BrandLinearGradient(id, 0f, 0f, 1f, 0f, new[] { solid });
        }

        private static void ParseFill(string raw, Dictionary<string, BrandLinearGradient> gradients, out int? fillRgb, out string fillGradientId)
        {
            fillRgb = null;
            fillGradientId = null;
            if (string.IsNullOrWhiteSpace(raw)) return;
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            {
                if (!trimmed.EndsWith(")", StringComparison.Ordinal)) return;
                var inner = trimmed.Substring(4, trimmed.Length - 5).Trim().Trim('\'', '"').Trim();
                if (inner.Length > 1 && inner[0] == '#' && gradients.ContainsKey(inner.Substring(1)))
                    fillGradientId = inner.Substring(1);
                return; // Local references only; unknown/unsupported URLs leave the shape unfilled.
            }
            fillRgb = ParseColor(trimmed);
        }

        private static bool TryParseFraction(string raw, float fallback, out float value)
        {
            value = fallback;
            if (raw == null) return true;
            var s = raw.Trim();
            bool percent = s.EndsWith("%", StringComparison.Ordinal);
            if (percent) s = s.Substring(0, s.Length - 1);
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
                || float.IsNaN(parsed) || float.IsInfinity(parsed)) return false;
            value = percent ? parsed / 100f : parsed;
            return true;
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
            if (TryParseColor(raw, out int? rgb)) return rgb;
            throw new FormatException("Unsupported brand color: " + raw);
        }

        private static bool TryParseColor(string raw, out int? rgb)
        {
            rgb = null;
            if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "none", StringComparison.OrdinalIgnoreCase))
                return true;
            var hex = raw.Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal)) hex = hex.Substring(1);
            if (hex.Length == 3)
                hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int parsed))
                return false;
            rgb = parsed;
            return true;
        }

        private static float ParseFloat(string raw, float fallback) =>
            string.IsNullOrWhiteSpace(raw) ? fallback : float.Parse(raw.Trim(), CultureInfo.InvariantCulture);
    }
}
