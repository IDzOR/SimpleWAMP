using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 About page: Identity card (brand logo + title + version + tagline), Components card, License + GitHub button.
    internal sealed class AboutPage : Panel
    {
        private const string Title = "SimpleWAMP";
        private static readonly string version = LauncherVersion.Text(typeof(AboutPage).Assembly);
        private static readonly string copyright = typeof(AboutPage).Assembly
            .GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        private string FooterText => string.IsNullOrEmpty(copyright) ? text.Get("License") : text.Get("License") + " · " + copyright;
        private readonly string folder;
        private readonly FlatButton githubButton;
        private KeyValuePair<string, string>[] components;
        private UiTheme theme;
        private double scale = 1.0;
        private Font titleFont, verFont, bodyFont, footerFont;
        private Localizer text;
        private Rectangle idCardRect, compCardRect, footerRect;
        private Bitmap logoGlowBitmap;
        private int logoGlowSize, logoGlowPadding;
        private bool logoGlowDark;

        internal AboutPage(string folder, string phpBranch, Action<string> dispatch)
        {
            this.folder = folder;
            components = PackageVersions.Read(folder, phpBranch).ToArray();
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

        // Components can be replaced while the launcher is open.
        internal void RefreshVersions(string phpBranch)
        {
            components = PackageVersions.Read(folder, phpBranch).ToArray();
            Invalidate();
        }

        internal void ApplyLayout(UiTheme palette, double uiScale, Localizer localizer)
        {
            theme = palette;
            scale = uiScale;
            text = localizer;
            BackColor = theme.Page;
            UiFonts.ReplaceOwned(ref titleFont, 18f, scale, FontStyle.Bold);
            UiFonts.ReplaceOwned(ref verFont, 12f, scale, FontStyle.Regular);
            UiFonts.ReplaceOwned(ref bodyFont, 12f, scale, FontStyle.Regular);
            UiFonts.ReplaceOwned(ref footerFont, 11f, scale, FontStyle.Regular);
            LayoutChildren();
            Invalidate();
        }

        private void LayoutChildren()
        {
            if (theme == null) return;
            int padX = DrawHelpers.Px(UiLayout.PagePadXLogical, scale);
            int padY = DrawHelpers.Px(UiLayout.PagePadYLogical, scale);
            int gap = DrawHelpers.Px(UiLayout.SectionGapLogical, scale);
            int innerW = Math.Max(180, Width - padX * 2);

            int idH = DrawHelpers.Px(UiLayout.AboutIdCardHeightLogical, scale);
            idCardRect = new Rectangle(padX, padY, innerW, idH);

            int rowH = DrawHelpers.Px(26, scale);
            int compH = DrawHelpers.Px(UiLayout.AboutCompCardPadYLogical, scale) + Math.Max(1, components.Length) * rowH;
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
            int logoX = idCardRect.X + DrawHelpers.Px(UiLayout.AboutIdCardPadXLogical, scale);
            int textX = IdentityTextX(logoX, logoSz);
            int textW = Math.Max(40, idCardRect.Right - textX - DrawHelpers.Px(UiLayout.AboutCompCardPadXLogical, scale));
            using (var graphics = CreateGraphics())
            using (var format = IdentityFormat())
            {
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                string suffix = LauncherVersion.AboutSuffix(version);
                int width = (int)Math.Ceiling(RunWidth(graphics, Title, titleFont, format)
                    + RunWidth(graphics, suffix, verFont, format) - InkInset(Title, titleFont, format));
                if (UiLayout.IsTextOverflowing(width, textW))
                    overflows.Add(UiLayout.FormatOverflowMessage("About.Title", Title + suffix, width, textW));
                string tagline = text.Get("Tagline");
                int taglineWidth = (int)Math.Ceiling(RunWidth(graphics, tagline, bodyFont, format) - InkInset(tagline, bodyFont, format));
                if (UiLayout.IsTextOverflowing(taglineWidth, textW))
                    overflows.Add(UiLayout.FormatOverflowMessage("About.Tagline", tagline, taglineWidth, textW));
            }

            int padX = DrawHelpers.Px(UiLayout.AboutCompCardPadXLogical, scale);
            int rowW = Math.Max(40, compCardRect.Width - padX * 2);
            for (int i = 0; i < components.Length; i++)
            {
                string ver = components[i].Value ?? text.Get("UnknownVersion");
                int total = UiOverflowCheck.MeasureWidth(components[i].Key, bodyFont) + DrawHelpers.Px(8, scale) + UiOverflowCheck.MeasureWidth(ver, bodyFont);
                if (UiLayout.IsTextOverflowing(total, rowW))
                    overflows.Add(UiLayout.FormatOverflowMessage("About.Component." + components[i].Key, components[i].Key + " " + ver, total, rowW));
            }

            int licW = Math.Max(40, githubButton.Left - footerRect.X - DrawHelpers.Px(8, scale));
            UiOverflowCheck.Check(overflows, "About.License", FooterText, footerFont, licW);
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
            int logoX = idCardRect.X + DrawHelpers.Px(UiLayout.AboutIdCardPadXLogical, scale);
            int logoY = idCardRect.Y + (idCardRect.Height - logoSz) / 2;
            DrawLogoGlow(g, logoX, logoY, logoSz, r, bw);
            BrandIcons.DrawLogo(g, new RectangleF(logoX, logoY, logoSz, logoSz), lightTheme: !theme.Dark);

            int textX = IdentityTextX(logoX, logoSz);
            int textW = Math.Max(40, idCardRect.Right - textX - DrawHelpers.Px(UiLayout.AboutCompCardPadXLogical, scale));
            int nameH = DrawHelpers.Px(22, scale);
            int tagH = DrawHelpers.Px(16, scale);
            int startY = idCardRect.Y + (idCardRect.Height - (nameH + tagH)) / 2;
            DrawIdentityText(g, textX, textW, startY, nameH, tagH);

            // Components card.
            DrawHelpers.FillAndDrawRounded(g, compCardRect, r, theme.Card, theme.Border, bw);
            int padX = DrawHelpers.Px(UiLayout.AboutCompCardPadXLogical, scale);
            int rowH = DrawHelpers.Px(26, scale);
            int rowTop = compCardRect.Y + DrawHelpers.Px(UiLayout.AboutCompCardPadYHalfLogical, scale);
            for (int i = 0; i < components.Length; i++)
            {
                int y = rowTop + i * rowH;
                if (i > 0)
                {
                    using (var pen = new Pen(theme.BorderSubtle, 1f))
                        g.DrawLine(pen, compCardRect.X + padX, y, compCardRect.Right - padX, y);
                }
                var rowRect = new Rectangle(compCardRect.X + padX, y, Math.Max(40, compCardRect.Width - padX * 2), rowH);
                TextRenderer.DrawText(g, components[i].Key, bodyFont, rowRect, theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                string ver = components[i].Value ?? text.Get("UnknownVersion");
                TextRenderer.DrawText(g, ver, bodyFont, rowRect, theme.Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            // Footer license text.
            var licRect = new Rectangle(footerRect.X, footerRect.Y, Math.Max(40, githubButton.Left - footerRect.X - DrawHelpers.Px(8, scale)), footerRect.Height);
            TextRenderer.DrawText(g, FooterText, footerFont, licRect, theme.Muted,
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

        // Preserve the original aligned ink edge (140 in the 100% window capture).
        private int IdentityTextX(int logoX, int logoSize) =>
            logoX + logoSize + DrawHelpers.Px(UiLayout.AboutIdCardPadXLogical + 4, scale);

        private static StringFormat IdentityFormat()
        {
            // The GDI+ generic format is shared on .NET Framework. Only mutate/dispose our copy.
            var format = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = StringAlignment.Near,
                LineAlignment = StringAlignment.Near
            };
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            return format;
        }

        private static float RunWidth(Graphics graphics, string value, Font font, StringFormat format) =>
            graphics.MeasureString(value, font, PointF.Empty, format).Width;

        // UiFonts supplies already-scaled pixel fonts. Convert only a point-based
        // fallback to the current graphics DPI; never derive the em from line height.
        private static float Ascent(Graphics graphics, Font font)
        {
            float emPixels = font.Unit == GraphicsUnit.Pixel ? font.Size : font.SizeInPoints * graphics.DpiY / 72f;
            var family = font.FontFamily;
            return emPixels * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style);
        }

        // Both runs start at the ink edge, regardless of the initial glyph's side bearing.
        private static float InkInset(string text, Font font, StringFormat format)
        {
            using (var outline = new GraphicsPath())
            using (var outlineFormat = new StringFormat(format))
            {
                outline.AddString(text, font.FontFamily, (int)font.Style, font.Size, PointF.Empty, outlineFormat);
                return outline.GetBounds().Left;
            }
        }

        private void DrawIdentityText(Graphics graphics, int x, int width, int y, int titleHeight, int taglineHeight)
        {
            var previousHint = graphics.TextRenderingHint;
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var format = IdentityFormat())
            using (var titleBrush = new SolidBrush(theme.Text))
            using (var versionBrush = new SolidBrush(theme.Muted))
            {
                float baseline = y + Ascent(graphics, titleFont);
                float titleX = x - InkInset(Title, titleFont, format);
                float versionX = titleX + RunWidth(graphics, Title, titleFont, format);
                float right = x + width;
                graphics.DrawString(Title, titleFont, titleBrush,
                    new RectangleF(titleX, y, right - titleX, titleHeight), format);
                graphics.DrawString(LauncherVersion.AboutSuffix(version), verFont, versionBrush,
                    new RectangleF(versionX, baseline - Ascent(graphics, verFont), Math.Max(0, right - versionX), titleHeight), format);
                string tagline = text.Get("Tagline");
                float taglineX = x - InkInset(tagline, bodyFont, format);
                // Center only the tagline; the two title runs stay top-aligned.
                using (var taglineFormat = new StringFormat(format))
                {
                    taglineFormat.Trimming = StringTrimming.EllipsisCharacter;
                    taglineFormat.LineAlignment = StringAlignment.Center;
                    graphics.DrawString(tagline, bodyFont, versionBrush,
                        new RectangleF(taglineX, y + titleHeight, right - taglineX, taglineHeight), taglineFormat);
                }
            }
            graphics.TextRenderingHint = previousHint;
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
