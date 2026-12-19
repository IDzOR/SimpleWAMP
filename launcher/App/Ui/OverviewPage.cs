using System;
using System.Drawing;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 Overview page: 2 horizontal server cards + 4 quick-action tiles.
    internal sealed class OverviewPage : Panel
    {
        private readonly ServerCard apacheCard;
        private readonly ServerCard mariaDbCard;
        private readonly FlatButton[] tiles;
        private UiTheme theme;
        private double scale = 1.0;
        private Font sectionFont;
        private Localizer text;
        private int quickLabelY;

        internal ServerCard ApacheCard => apacheCard;
        internal ServerCard MariaDbCard => mariaDbCard;
        internal Control LogsButton => tiles[3];

        internal OverviewPage(Action<string> dispatch, Action<int> openConflictPort)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            apacheCard = new ServerCard(ServerKind.Apache, UiIcon.Feather, supportsRestart: true);
            mariaDbCard = new ServerCard(ServerKind.MariaDb, UiIcon.Database, supportsRestart: true);
            apacheCard.PrimaryActionClicked += () => dispatch(ServerCardLogic.PrimaryCommand(ServerKind.Apache));
            apacheCard.RestartClicked += () => dispatch(ServerCardLogic.RestartCommand(ServerKind.Apache));
            apacheCard.ChangePortClicked += () => openConflictPort(0);
            mariaDbCard.PrimaryActionClicked += () => dispatch(ServerCardLogic.PrimaryCommand(ServerKind.MariaDb));
            mariaDbCard.RestartClicked += () => dispatch(ServerCardLogic.RestartCommand(ServerKind.MariaDb));
            mariaDbCard.ChangePortClicked += () => openConflictPort(1);
            Controls.Add(apacheCard);
            Controls.Add(mariaDbCard);

            tiles = new[]
            {
                MakeTile("OpenLocalhost", UiIcon.Globe, false, dispatch),
                MakeTile("PhpMyAdmin", UiIcon.Database, false, dispatch),
                MakeTile("OpenRoot", UiIcon.Folder, false, dispatch),
                MakeTile("Logs", UiIcon.Document, true, dispatch)
            };
            foreach (var tile in tiles) Controls.Add(tile);
        }

        private static FlatButton MakeTile(string command, UiIcon icon, bool chevron, Action<string> dispatch)
        {
            var b = new FlatButton
            {
                Name = command,
                Kind = FlatButtonKind.Tile,
                Icon = icon,
                ShowChevronCorner = chevron
            };
            b.Click += (_, __) => dispatch(command);
            return b;
        }

        internal void ApplyText(Localizer localizer)
        {
            text = localizer;
            tiles[0].Text = tiles[0].AccessibleName = text.Get("OpenLocalhost");
            tiles[1].Text = tiles[1].AccessibleName = "phpMyAdmin";
            tiles[2].Text = tiles[2].AccessibleName = text.Get("OpenRoot");
            tiles[3].Text = tiles[3].AccessibleName = text.Get("Logs");
            Invalidate();
        }

        internal void ApplyLayout(UiTheme palette, double uiScale, Localizer localizer)
        {
            theme = palette;
            scale = uiScale;
            text = localizer;
            BackColor = theme.Page;
            UiFonts.ReplaceOwned(ref sectionFont, 11f, scale, FontStyle.Bold);
            LayoutChildren();
            Invalidate();
        }

        internal void LayoutChildren()
        {
            if (theme == null) return;
            int padX = DrawHelpers.Px(UiLayout.PagePadXLogical, scale);
            int padY = DrawHelpers.Px(UiLayout.PagePadYLogical, scale);
            int gap = DrawHelpers.Px(UiLayout.SectionGapLogical, scale);
            int innerW = Math.Max(100, Width - padX * 2);

            int y = padY;
            int h1 = apacheCard.DesiredHeight(scale);
            apacheCard.Bounds = new Rectangle(padX, y, innerW, h1);
            apacheCard.ApplyLayout(theme, scale, text);
            y += h1 + gap;

            int h2 = mariaDbCard.DesiredHeight(scale);
            mariaDbCard.Bounds = new Rectangle(padX, y, innerW, h2);
            mariaDbCard.ApplyLayout(theme, scale, text);
            y += h2 + DrawHelpers.Px(UiLayout.OverviewQuickLabelGapLogical, scale);

            int labelY = y;
            y += DrawHelpers.Px(UiLayout.OverviewQuickLabelHeightLogical, scale);

            int tileH = DrawHelpers.Px(56, scale);
            int tileW = (innerW - gap * 3) / 4;
            for (int i = 0; i < tiles.Length; i++)
            {
                int x = padX + i * (tileW + gap);
                int w = i == tiles.Length - 1 ? padX + innerW - x : tileW;
                tiles[i].Bounds = new Rectangle(x, y, Math.Max(20, w), tileH);
                tiles[i].ApplyStyle(theme, scale);
            }
            // The heading is painted by the page, not by the controls that moved.
            UiLayout.UpdateOverviewLabelPosition(ref quickLabelY, labelY, Invalidate);
        }

        internal void CollectTextOverflows(System.Collections.Generic.List<string> overflows)
        {
            if (theme == null || text == null || sectionFont == null) return;
            apacheCard.CollectTextOverflows(overflows);
            mariaDbCard.CollectTextOverflows(overflows);
            int padX = DrawHelpers.Px(UiLayout.PagePadXLogical, scale);
            UiOverflowCheck.Check(overflows, "Overview.QuickActions", text.Get("QuickActions"), sectionFont, Math.Max(40, Width - padX * 2), noPadding: false);
            foreach (var tile in tiles)
                tile.CollectTextOverflows(overflows, "Overview.Tile." + tile.Name);
            if (tiles.Length > 0 && UiLayout.IsVerticallyClipped(tiles[0].Bottom, Height))
                overflows.Add(UiLayout.FormatVerticalClipMessage("Overview.Tiles", tiles[0].Bottom, Height));
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) LayoutChildren();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (theme == null || text == null || sectionFont == null) return;
            int padX = DrawHelpers.Px(UiLayout.PagePadXLogical, scale);
            var labelRect = new Rectangle(padX, quickLabelY, Math.Max(40, Width - padX * 2), DrawHelpers.Px(UiLayout.OverviewQuickLabelHeightLogical, scale));
            TextRenderer.DrawText(e.Graphics, text.Get("QuickActions"), sectionFont, labelRect, theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) UiFonts.DisposeOwned(ref sectionFont);
        }
    }
}
