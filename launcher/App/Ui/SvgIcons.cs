using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace SimpleWamp.App.Ui
{
    internal enum UiIcon
    {
        Overview,
        Cog,
        Info,
        Globe,
        Database,
        Folder,
        Document,
        Feather,
        ChevronDown,
        Check,
        External,
        Restart,
        Close,
        Download,
        Trash
    }

    // Original monoline vector icons (viewBox 24x24, stroke 1.65, round cap/join).
    internal static class SvgIcons
    {
        internal static void Draw(Graphics g, UiIcon icon, RectangleF bounds, Color color, float strokeInViewBox = 1.65f)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float scale = Math.Min(bounds.Width, bounds.Height) / 24f;
                float dx = bounds.X + (bounds.Width - 24f * scale) / 2f;
                float dy = bounds.Y + (bounds.Height - 24f * scale) / 2f;
                g.TranslateTransform(dx, dy);
                g.ScaleTransform(scale, scale);

                using (var pen = new Pen(color, strokeInViewBox) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (var dotBrush = new SolidBrush(color))
                {
                    switch (icon)
                    {
                        case UiIcon.Overview:
                            DrawRoundedBox(g, pen, 3, 4, 18, 16, 3);
                            Dot(g, dotBrush, 7.5f, 9f, strokeInViewBox);
                            Dot(g, dotBrush, 7.5f, 15f, strokeInViewBox);
                            g.DrawLine(pen, 11f, 9f, 17f, 9f);
                            g.DrawLine(pen, 11f, 15f, 17f, 15f);
                            break;

                        case UiIcon.Cog:
                            using (var path = new GraphicsPath())
                            {
                                path.AddPolygon(new[]
                                {
                                    new PointF(10f, 3f), new PointF(14f, 3f), new PointF(14.6f, 5.4f), new PointF(16.2f, 6.3f),
                                    new PointF(18.6f, 5.6f), new PointF(20.6f, 9.1f), new PointF(18.8f, 10.8f), new PointF(18.8f, 13.2f),
                                    new PointF(20.6f, 14.9f), new PointF(18.6f, 18.4f), new PointF(16.2f, 17.7f), new PointF(14.6f, 18.6f),
                                    new PointF(14f, 21f), new PointF(10f, 21f), new PointF(9.4f, 18.6f), new PointF(7.8f, 17.7f),
                                    new PointF(5.4f, 18.4f), new PointF(3.4f, 14.9f), new PointF(5.2f, 13.2f), new PointF(5.2f, 10.8f),
                                    new PointF(3.4f, 9.1f), new PointF(5.4f, 5.6f), new PointF(7.8f, 6.3f), new PointF(9.4f, 5.4f)
                                });
                                g.DrawPath(pen, path);
                            }
                            g.DrawEllipse(pen, 9f, 9f, 6f, 6f);
                            break;

                        case UiIcon.Info:
                            g.DrawEllipse(pen, 3f, 3f, 18f, 18f);
                            g.DrawLine(pen, 12f, 11f, 12f, 16f);
                            Dot(g, dotBrush, 12f, 8f, strokeInViewBox);
                            break;

                        case UiIcon.Globe:
                            g.DrawEllipse(pen, 3f, 3f, 18f, 18f);
                            g.DrawLine(pen, 3f, 12f, 21f, 12f);
                            using (var meridian = new GraphicsPath())
                            {
                                meridian.AddBezier(12f, 3f, 9.8f, 5.4f, 8.5f, 8.6f, 8.5f, 12f);
                                meridian.AddBezier(8.5f, 12f, 8.5f, 15.4f, 9.8f, 18.6f, 12f, 21f);
                                meridian.AddBezier(12f, 21f, 14.2f, 18.6f, 15.5f, 15.4f, 15.5f, 12f);
                                meridian.AddBezier(15.5f, 12f, 15.5f, 8.6f, 14.2f, 5.4f, 12f, 3f);
                                g.DrawPath(pen, meridian);
                            }
                            break;

                        case UiIcon.Database:
                            g.DrawEllipse(pen, 4f, 3f, 16f, 6f);
                            g.DrawLine(pen, 4f, 6f, 4f, 18f);
                            g.DrawLine(pen, 20f, 6f, 20f, 18f);
                            g.DrawArc(pen, 4f, 9f, 16f, 6f, 0f, 180f);
                            g.DrawArc(pen, 4f, 15f, 16f, 6f, 0f, 180f);
                            break;

                        case UiIcon.Folder:
                            using (var folder = new GraphicsPath())
                            {
                                folder.AddArc(3f, 5f, 4f, 4f, 180f, 90f);
                                folder.AddLine(5f, 5f, 9f, 5f);
                                folder.AddLine(9f, 5f, 11f, 7f);
                                folder.AddLine(11f, 7f, 19f, 7f);
                                folder.AddArc(17f, 7f, 4f, 4f, 270f, 90f);
                                folder.AddLine(21f, 9f, 21f, 18f);
                                folder.AddArc(17f, 16f, 4f, 4f, 0f, 90f);
                                folder.AddLine(19f, 20f, 5f, 20f);
                                folder.AddArc(3f, 16f, 4f, 4f, 90f, 90f);
                                folder.CloseFigure();
                                g.DrawPath(pen, folder);
                            }
                            break;

                        case UiIcon.Document:
                            using (var doc = new GraphicsPath())
                            {
                                doc.AddLines(new[]
                                {
                                    new PointF(6f, 3f), new PointF(13f, 3f), new PointF(18f, 8f),
                                    new PointF(18f, 21f), new PointF(6f, 21f)
                                });
                                doc.CloseFigure();
                                g.DrawPath(pen, doc);
                            }
                            g.DrawLines(pen, new[] { new PointF(13f, 3f), new PointF(13f, 8f), new PointF(18f, 8f) });
                            g.DrawLine(pen, 9f, 12f, 15f, 12f);
                            g.DrawLine(pen, 9f, 16f, 15f, 16f);
                            break;

                        case UiIcon.Feather:
                            // Feather icon, viewBox 24, 1.65 stroke with round caps.
                            using (var feather = new GraphicsPath())
                            {
                                feather.AddBeziers(new[] { new PointF(20, 4), new PointF(12, 4), new PointF(7, 8.5f), new PointF(7, 15),
                                    new PointF(7, 16.2f), new PointF(7.2f, 17.3f), new PointF(7.6f, 18.3f) });
                                feather.StartFigure();
                                feather.AddBeziers(new[] { new PointF(20, 4), new PointF(20, 12), new PointF(15.5f, 18), new PointF(8, 18),
                                    new PointF(7.6f, 18), new PointF(7.2f, 18), new PointF(6.8f, 17.9f) });
                                feather.StartFigure();
                                feather.AddLine(4, 21, 13, 12);
                                g.DrawPath(pen, feather);
                            }
                            break;

                        case UiIcon.ChevronDown:
                            g.DrawLines(pen, new[] { new PointF(6f, 9f), new PointF(12f, 15f), new PointF(18f, 9f) });
                            break;

                        case UiIcon.Check:
                            g.DrawLines(pen, new[] { new PointF(5f, 12f), new PointF(9.5f, 16.5f), new PointF(19f, 6.5f) });
                            break;

                        case UiIcon.External:
                            g.DrawLines(pen, new[] { new PointF(13f, 5f), new PointF(19f, 5f), new PointF(19f, 11f) });
                            g.DrawLine(pen, 19f, 5f, 11f, 13f);
                            g.DrawLines(pen, new[] { new PointF(10f, 6f), new PointF(5f, 6f), new PointF(5f, 19f), new PointF(18f, 19f), new PointF(18f, 14f) });
                            break;

                        case UiIcon.Restart:
                            g.DrawArc(pen, 4.5f, 4.5f, 15f, 15f, 40f, 290f);
                            g.DrawLines(pen, new[] { new PointF(16.5f, 4.5f), new PointF(19.5f, 7.5f), new PointF(16f, 8.5f) });
                            break;

                        case UiIcon.Download:
                            g.DrawLine(pen, 12f, 3.5f, 12f, 15f);
                            g.DrawLines(pen, new[] { new PointF(7f, 10.5f), new PointF(12f, 15.5f), new PointF(17f, 10.5f) });
                            g.DrawLine(pen, 4.5f, 20f, 19.5f, 20f);
                            break;

                        case UiIcon.Trash:
                            g.DrawLine(pen, 4f, 6.5f, 20f, 6.5f);
                            g.DrawLines(pen, new[] { new PointF(9f, 6.5f), new PointF(9f, 3.5f), new PointF(15f, 3.5f), new PointF(15f, 6.5f) });
                            g.DrawLines(pen, new[] { new PointF(6f, 6.5f), new PointF(7f, 20.5f), new PointF(17f, 20.5f), new PointF(18f, 6.5f) });
                            g.DrawLine(pen, 10f, 10.5f, 10f, 16.5f);
                            g.DrawLine(pen, 14f, 10.5f, 14f, 16.5f);
                            break;

                        case UiIcon.Close:
                            g.DrawLine(pen, 6f, 6f, 18f, 18f);
                            g.DrawLine(pen, 18f, 6f, 6f, 18f);
                            break;
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static void DrawRoundedBox(Graphics g, Pen pen, float x, float y, float w, float h, float r)
        {
            using (var path = DrawHelpers.RoundedRect(new RectangleF(x, y, w, h), r))
                g.DrawPath(pen, path);
        }

        private static void Dot(Graphics g, Brush brush, float cx, float cy, float stroke)
        {
            float r = stroke * 0.55f;
            g.FillEllipse(brush, cx - r, cy - r, r * 2f, r * 2f);
        }
    }
}
