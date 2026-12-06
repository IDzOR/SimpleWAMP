using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    internal enum ChipTone { Ok, Warn, Off }

    // Slim top strip in client area aligned with the native title bar: shows the V2 summary status chip.
    internal sealed class TopStrip : Panel
    {
        private UiTheme theme;
        private double scale = 1.0;
        private Font font;
        private string chipText = string.Empty;
        private ChipTone chipTone = ChipTone.Off;

        internal TopStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal void ApplyStyle(UiTheme palette, double uiScale)
        {
            theme = palette;
            scale = uiScale;
            BackColor = theme.Bar;
            UiFonts.ReplaceOwned(ref font, 11f, scale, FontStyle.Bold);
            Invalidate();
        }

        internal void UpdateSummary(ServerStatus apache, ServerStatus db, bool hasConflict, Localizer text)
        {
            int running = (apache == ServerStatus.Running ? 1 : 0) + (db == ServerStatus.Running ? 1 : 0);
            bool warn = hasConflict || IsWarn(apache) || IsWarn(db);
            ChipTone nextTone = running == 2 && !warn ? ChipTone.Ok : (warn || running > 0) ? ChipTone.Warn : ChipTone.Off;
            string nextText = running == 2 && !warn ? text.Get("AllRunning") : text.Format("SomeRunning", running);
            if (nextTone != chipTone || nextText != chipText)
            {
                chipTone = nextTone;
                chipText = nextText;
                Invalidate();
            }
        }

        private static bool IsWarn(ServerStatus s) =>
            s == ServerStatus.Starting || s == ServerStatus.Stopping || s == ServerStatus.Restarting || s == ServerStatus.Unresponsive;

        internal void CollectTextOverflows(System.Collections.Generic.List<string> overflows)
        {
            if (string.IsNullOrEmpty(chipText) || font == null) return;
            int pillW = Math.Min(DrawHelpers.MeasurePillWidth(chipText, font, scale), Math.Max(0, Width - DrawHelpers.Px(24, scale)));
            UiOverflowCheck.Check(overflows, "TopStrip.Chip", chipText, font, DrawHelpers.PillTextAvailableWidth(pillW, scale), noPadding: true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (theme == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var bg = new SolidBrush(theme.Bar))
                g.FillRectangle(bg, ClientRectangle);
            using (var pen = new Pen(theme.Border, 1f))
                g.DrawLine(pen, 0, Height - 1, Width, Height - 1);

            if (!string.IsNullOrEmpty(chipText) && font != null)
            {
                int pillH = DrawHelpers.Px(20, scale);
                int pillW = DrawHelpers.MeasurePillWidth(chipText, font, scale);
                int padRight = DrawHelpers.Px(12, scale);
                var rect = new Rectangle(Math.Max(DrawHelpers.Px(12, scale), Width - pillW - padRight), (Height - pillH) / 2, pillW, pillH);
                Color fill = chipTone == ChipTone.Ok ? theme.GreenBg : chipTone == ChipTone.Warn ? theme.AmberBg : theme.GrayBg;
                Color fg = chipTone == ChipTone.Ok ? theme.Green : chipTone == ChipTone.Warn ? theme.Amber : theme.Gray;
                DrawHelpers.DrawPill(g, rect, fill, fg, chipText, font, scale);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) UiFonts.DisposeOwned(ref font);
        }
    }
}
