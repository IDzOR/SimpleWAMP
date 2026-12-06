using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 About page: Identity card (brand logo + title + version + tagline), Components card, License + GitHub button.
    internal sealed class AboutPage : Panel
    {
        private readonly string folder;
        private readonly FlatButton githubButton;
        private readonly KeyValuePair<string, string>[] components;
        private UiTheme theme;
        private double scale = 1.0;
        private Font titleFont, verFont, bodyFont, footerFont;
        private Localizer text;
        private Rectangle idCardRect, compCardRect, footerRect;
        private Bitmap logoGlowBitmap;
        private int logoGlowSize, logoGlowPadding;
        private bool logoGlowDark;

        internal AboutPage(string folder, Action<string> dispatch)
        {
            this.folder = folder;
            components = PackageVersions.Read(folder).ToArray();
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            githubButton = new FlatButton
            {
                Name = "GitHub",
                Kind = FlatButtonKind.Outline,
                Text = "GitHub",
                AccessibleName = "GitHub",
                TrailingIcon = UiIcon.External
            };
            githubButton.Click += (_, __) => dispatch("GitHub");
            Controls.Add(githubButton);
        }

        internal void ApplyLayout(UiTheme palette, double uiScale, Localizer localizer)
        {
            theme = palette;
            scale = uiScale;
            text = localizer;
            BackColor = theme.Page;
            UiFonts.ReplaceOwned(ref titleFont, 18f, scale, FontStyle.Bold);
            UiFonts.ReplaceOwned(ref verFont, 12f, scale, FontStyle.Bold);
            UiFonts.ReplaceOwned(ref bodyFont, 12f, scale, FontStyle.Regular);
            UiFonts.ReplaceOwned(ref footerFont, 11f, scale, FontStyle.Regular);
            LayoutChildren();
            Invalidate();
        }

        private void LayoutChildren()
        {
            if (theme == null) return;
            int padX = DrawHelpers.Px(12, scale);
            int padY = DrawHelpers.Px(10, scale);
            int gap = DrawHelpers.Px(8, scale);
            int innerW = Math.Max(180, Width - padX * 2);

            int idH = DrawHelpers.Px(68, scale);
            idCardRect = new Rectangle(padX, padY, innerW, idH);

            int rowH = DrawHelpers.Px(26, scale);
            int compH = DrawHelpers.Px(8, scale) + Math.Max(1, components.Length) * rowH;
            compCardRect = new Rectangle(padX, idCardRect.Bottom + gap, innerW, compH);

            int btnH = DrawHelpers.Px(26, scale);
            githubButton.ApplyStyle(theme, scale);
            int btnPrefW = DrawHelpers.Px(88, scale);
            int iconExtra = DrawHelpers.Px(13, scale) + DrawHelpers.Px(5, scale) + DrawHelpers.Px(18, scale);
            int btnW = UiLayout.ComputeButtonWidth(btnPrefW, githubButton.MeasureTextWidth(), iconExtra, Math.Max(btnPrefW, innerW / 2));
            int footY = Math.Max(compCardRect.Bottom + gap, Height - padY - btnH);
            footerRect = new Rectangle(padX, footY, innerW, btnH);
            githubButton.Bounds = new Rectangle(footerRect.Right - btnW, footY, btnW, btnH);
        }

        internal void CollectTextOverflows(List<string> overflows)
        {
            if (theme == null || text == null || titleFont == null) return;
            int logoSz = DrawHelpers.Px(46, scale);
            int logoX = idCardRect.X + DrawHelpers.Px(14, scale);
            int textX = logoX + logoSz + DrawHelpers.Px(14, scale);
            int textW = Math.Max(40, idCardRect.Right - textX - DrawHelpers.Px(12, scale));
            string version = typeof(AboutPage).Assembly.GetName().Version?.ToString() ?? "1.0.0.0";
            UiOverflowCheck.Check(overflows, "About.Title", "SimpleWAMP", titleFont, textW);
            UiOverflowCheck.Check(overflows, "About.Version", text.Format("VersionLabel", version), verFont, textW);
            UiOverflowCheck.Check(overflows, "About.Tagline", text.Get("Tagline"), bodyFont, textW);

            int padX = DrawHelpers.Px(12, scale);
            int rowW = Math.Max(40, compCardRect.Width - padX * 2 - DrawHelpers.Px(21, scale));
            for (int i = 0; i < components.Length; i++)
            {
                string ver = components[i].Value ?? text.Get("UnknownVersion");
                int total = UiOverflowCheck.MeasureWidth(components[i].Key, bodyFont) + DrawHelpers.Px(8, scale) + UiOverflowCheck.MeasureWidth(ver, bodyFont);
                if (UiLayout.IsTextOverflowing(total, rowW))
                    overflows.Add(UiLayout.FormatOverflowMessage("About.Component." + components[i].Key, components[i].Key + " " + ver, total, rowW));
            }

            int licW = Math.Max(40, githubButton.Left - footerRect.X - DrawHelpers.Px(8, scale));
            UiOverflowCheck.Check(overflows, "About.License", text.Get("License"), footerFont, licW);
            githubButton.CollectTextOverflows(overflows, "About.Button.GitHub");
            if (UiLayout.IsVerticallyClipped(footerRect.Bottom, Height))
                overflows.Add(UiLayout.FormatVerticalClipMessage("About.Footer", footerRect.Bottom, Height));
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) LayoutChildren();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (theme == null || text == null || titleFont == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float r = DrawHelpers.Px(8, scale);
            float bw = Math.Max(1f, (float)Math.Round(scale));

            // Identity card.
            DrawHelpers.FillAndDrawRounded(g, idCardRect, r, theme.Card, theme.Border, bw);
            int logoSz = DrawHelpers.Px(46, scale);
            int logoX = idCardRect.X + DrawHelpers.Px(14, scale);
            int logoY = idCardRect.Y + (idCardRect.Height - logoSz) / 2;
            DrawLogoGlow(g, logoX, logoY, logoSz, r, bw);
            BrandIcons.DrawLogo(g, new RectangleF(logoX, logoY, logoSz, logoSz), lightTheme: !theme.Dark);

            int textX = logoX + logoSz + DrawHelpers.Px(14, scale);
            int textW = Math.Max(40, idCardRect.Right - textX - DrawHelpers.Px(12, scale));
            int nameH = DrawHelpers.Px(22, scale);
            int verH = DrawHelpers.Px(16, scale);
            int tagH = DrawHelpers.Px(16, scale);
            int startY = idCardRect.Y + (idCardRect.Height - (nameH + verH + tagH)) / 2;
            TextRenderer.DrawText(g, "SimpleWAMP", titleFont, new Rectangle(textX, startY, textW, nameH), theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            string version = typeof(AboutPage).Assembly.GetName().Version?.ToString() ?? "1.0.0.0";
            TextRenderer.DrawText(g, text.Format("VersionLabel", version), verFont, new Rectangle(textX, startY + nameH, textW, verH), theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, text.Get("Tagline"), bodyFont, new Rectangle(textX, startY + nameH + verH, textW, tagH), theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // Components card.
            DrawHelpers.FillAndDrawRounded(g, compCardRect, r, theme.Card, theme.Border, bw);
            int padX = DrawHelpers.Px(12, scale);
            int rowH = DrawHelpers.Px(26, scale);
            int rowTop = compCardRect.Y + DrawHelpers.Px(4, scale);
            for (int i = 0; i < components.Length; i++)
            {
                int y = rowTop + i * rowH;
                if (i > 0)
                {
                    using (var pen = new Pen(theme.BorderSubtle, 1f))
                        g.DrawLine(pen, compCardRect.X + padX, y, compCardRect.Right - padX, y);
                }
                var rowRect = new Rectangle(compCardRect.X + padX, y, Math.Max(40, compCardRect.Width - padX * 2), rowH);
                UiIcon? componentIcon = components[i].Key == "Apache" ? UiIcon.Feather
                    : components[i].Key == "MariaDB" ? UiIcon.Database : (UiIcon?)null;
                int iconSize = DrawHelpers.Px(16, scale);
                if (componentIcon.HasValue)
                    SvgIcons.Draw(g, componentIcon.Value, new RectangleF(rowRect.X, y + (rowH - iconSize) / 2f, iconSize, iconSize), theme.Muted);
                int iconSpace = DrawHelpers.Px(21, scale);
                var nameRect = new Rectangle(rowRect.X + iconSpace, y, Math.Max(0, rowRect.Width - iconSpace), rowH);
                TextRenderer.DrawText(g, components[i].Key, bodyFont, nameRect, theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                string ver = components[i].Value ?? text.Get("UnknownVersion");
                TextRenderer.DrawText(g, ver, bodyFont, rowRect, theme.Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            // Footer license text.
            var licRect = new Rectangle(footerRect.X, footerRect.Y, Math.Max(40, githubButton.Left - footerRect.X - DrawHelpers.Px(8, scale)), footerRect.Height);
            TextRenderer.DrawText(g, text.Get("License"), footerFont, licRect, theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void EnsureLogoGlow(int logoSz, bool isDark)
        {
            if (logoGlowBitmap != null && logoGlowSize == logoSz && logoGlowDark == isDark) return;
            DisposeLogoGlow();
            if (logoSz <= 0) return;
            var glow = BrandGlow.Render(BrandIcons.BigLogo, logoSz, isDark);
            logoGlowBitmap = BrandIcons.CreateBitmapFromRaster(glow.Image);
            logoGlowSize = logoSz;
            logoGlowPadding = glow.Padding;
            logoGlowDark = isDark;
        }

        private void DrawLogoGlow(Graphics g, int logoX, int logoY, int logoSz, float cardRadius, float borderWidth)
        {
            EnsureLogoGlow(logoSz, theme.Dark);
            if (logoGlowBitmap == null) return;
            var state = g.Save();
            try
            {
                var innerCard = new RectangleF(idCardRect.X + borderWidth, idCardRect.Y + borderWidth,
                    Math.Max(1f, idCardRect.Width - borderWidth * 2f), Math.Max(1f, idCardRect.Height - borderWidth * 2f));
                using (var clipPath = DrawHelpers.RoundedRect(innerCard, Math.Max(0f, cardRadius - borderWidth)))
                {
                    g.SetClip(clipPath, CombineMode.Intersect);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(logoGlowBitmap, logoX - logoGlowPadding, logoY - logoGlowPadding,
                        logoGlowBitmap.Width, logoGlowBitmap.Height);
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private void DisposeLogoGlow()
        {
            if (logoGlowBitmap != null)
            {
                logoGlowBitmap.Dispose();
                logoGlowBitmap = null;
            }
            logoGlowSize = 0;
            logoGlowPadding = 0;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                DisposeLogoGlow();
                UiFonts.DisposeOwned(ref titleFont);
                UiFonts.DisposeOwned(ref verFont);
                UiFonts.DisposeOwned(ref bodyFont);
                UiFonts.DisposeOwned(ref footerFont);
            }
        }
    }
}
