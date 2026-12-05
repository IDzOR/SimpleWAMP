using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace SimpleWamp.App.Ui
{
    internal static class DrawHelpers
    {
        private static readonly string FontFamilyName = PickFontFamily();

        private static string PickFontFamily()
        {
            try
            {
                using (var installed = new InstalledFontCollection())
                {
                    var names = installed.Families.Select(f => f.Name).ToArray();
                    foreach (var candidate in new[] { "Segoe UI Variable Text", "Segoe UI Variable", "Segoe UI" })
                        if (names.Any(n => string.Equals(n, candidate, StringComparison.OrdinalIgnoreCase)))
                            return candidate;
                }
            }
            catch { /* Fall back to Segoe UI. */ }
            return "Segoe UI";
        }

        internal static Font MakeFont(float pxAt100, double scale, FontStyle style = FontStyle.Regular)
        {
            float px = Math.Max(8f, (float)Math.Round(pxAt100 * scale));
            return new Font(FontFamilyName, px, style, GraphicsUnit.Pixel);
        }

        internal static int Px(double units, double scale) => (int)Math.Round(units * scale);

        internal static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f);
            if (r <= 0.1f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float d = r * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void FillRounded(Graphics g, RectangleF rect, float radius, Color fill)
        {
            using (var path = RoundedRect(rect, radius))
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
        }

        internal static void DrawRounded(Graphics g, RectangleF rect, float radius, Color border, float width = 1f)
        {
            float inset = width / 2f;
            var r = new RectangleF(rect.X + inset, rect.Y + inset, Math.Max(0, rect.Width - width), Math.Max(0, rect.Height - width));
            using (var path = RoundedRect(r, Math.Max(0, radius - inset)))
            using (var pen = new Pen(border, width))
                g.DrawPath(pen, path);
        }

        internal static void FillAndDrawRounded(Graphics g, RectangleF rect, float radius, Color fill, Color border, float borderWidth = 1f)
        {
            FillRounded(g, rect, radius, fill);
            if (borderWidth > 0f && border.A > 0) DrawRounded(g, rect, radius, border, borderWidth);
        }

        internal static void DrawPill(Graphics g, Rectangle bounds, Color fill, Color fg, string label, Font font, double scale)
        {
            float radius = bounds.Height / 2f;
            FillRounded(g, bounds, radius, fill);
            int dot = Math.Max(5, Px(7, scale));
            int padX = Px(8, scale);
            int gap = Px(5, scale);
            float dotY = bounds.Y + (bounds.Height - dot) / 2f;
            using (var brush = new SolidBrush(fg))
                g.FillEllipse(brush, bounds.X + padX, dotY, dot, dot);
            var textRect = new Rectangle(bounds.X + padX + dot + gap, bounds.Y, Math.Max(0, bounds.Width - padX - dot - gap - padX / 2), bounds.Height);
            TextRenderer.DrawText(g, label, font, textRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        internal static int MeasurePillWidth(string label, Font font, double scale)
        {
            var size = TextRenderer.MeasureText(label ?? string.Empty, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            return Px(8, scale) + Math.Max(5, Px(7, scale)) + Px(5, scale) + size.Width + Px(8, scale);
        }

        internal static void DrawFocusRing(Graphics g, Rectangle rect, float radius, Color accent, double scale)
        {
            float w = Math.Max(1.5f, (float)(2.0 * scale));
            DrawRounded(g, rect, radius, accent, w);
        }
    }
}
