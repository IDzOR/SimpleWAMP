using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // PHP versions as tiles, one line of details with the actions, and two switches that help old sites.
    internal sealed class PhpPage : Panel
    {
        private const int Columns = 5;
        private readonly string folder;
        private readonly List<PhpTileButton> tiles = new List<PhpTileButton>();
        private readonly FlatButton primary = new FlatButton { Name = "PhpPrimary" };
        private readonly FlatButton secondary = new FlatButton { Name = "PhpSecondary" };
        private readonly ToggleSwitch errors = new ToggleSwitch { Name = "ShowPhpErrors" };
        private readonly ToggleSwitch strict = new ToggleSwitch { Name = "StrictSql" };
        private readonly ToolTip tip = new ToolTip { InitialDelay = 400, AutoPopDelay = 8000 };
        private readonly bool preview;
        private UiTheme theme;
        private double scale = 1.0;
        private Localizer text;
        private Font labelFont, titleFont, noteFont;
        private Rectangle versionsCard, detailCard, errorsCard, strictCard;
        private int supportedLabelY, oldLabelY;
        private PhpDetail detail = new PhpDetail();
        private bool synchronizing, blocked;

        internal PhpPageModel Model { get; } = new PhpPageModel();
        internal string ActiveVersion => Model.ActiveBranch == null ? null : Model.Installation(Model.ActiveBranch)?.VersionLabel;

        internal event Action<PhpAction, string> ActionRequested;
        internal event Action<Action<LauncherSettings>> SettingRequested;

        internal PhpPage(string folder, LauncherSettings settings, Localizer text, bool preview)
        {
            this.folder = folder;
            this.text = text;
            this.preview = preview;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            primary.Click += (_, __) => Request(detail.Primary);
            secondary.Click += (_, __) => Request(detail.Secondary);
            errors.CheckedChanged += (_, __) => { if (!synchronizing) SettingRequested?.Invoke(choice => choice.ShowPhpErrors = errors.Checked); };
            strict.CheckedChanged += (_, __) => { if (!synchronizing) SettingRequested?.Invoke(choice => choice.StrictSql = strict.Checked); };
            Controls.Add(primary);
            Controls.Add(secondary);
            Controls.Add(errors);
            Controls.Add(strict);
            Sync(settings, text);
        }

        internal void Sync(LauncherSettings settings, Localizer localizer)
        {
            text = localizer;
            synchronizing = true;
            errors.Checked = settings.ShowPhpErrors;
            strict.Checked = settings.StrictSql;
            synchronizing = false;
            foreach (var toggle in new[] { errors, strict })
            {
                toggle.Text = toggle.AccessibleName = text.Get(toggle.Name);
                toggle.Note = text.Get(toggle.Name + "Note");
                toggle.AccessibleDescription = text.Get(toggle.Name + "Tip");
                tip.SetToolTip(toggle, toggle.AccessibleDescription);
            }
            Rescan(settings.PhpBranch);
        }

        // Folders can be added or removed while the launcher is open.
        internal void Rescan(string branch)
        {
            Model.Update(PhpRuntime.Scan(folder), branch, PhpMyAdminInstallations.Select(folder, "5.6") != null);
            RefreshState();
        }

        internal void SetBlocked(bool value)
        {
            if (blocked == value) return;
            blocked = value;
            RefreshState();
        }

        private void Request(PhpAction action)
        {
            var branch = Model.SelectedBranch;
            if (action == PhpAction.AskDelete || action == PhpAction.Keep) Model.AskDelete(action == PhpAction.AskDelete);
            else ActionRequested?.Invoke(action, branch);
            RefreshState();
        }

        internal void RefreshState()
        {
            var states = Model.Tiles();
            while (tiles.Count > states.Count)
            {
                var last = tiles[tiles.Count - 1];
                tiles.RemoveAt(tiles.Count - 1);
                Controls.Remove(last);
                last.Dispose();
            }
            while (tiles.Count < states.Count)
            {
                var tile = new PhpTileButton { TabIndex = tiles.Count };
                tile.Click += (sender, _) => { Model.Select(((PhpTileButton)sender).Text); RefreshState(); };
                tiles.Add(tile);
                Controls.Add(tile);
            }
            for (int i = 0; i < states.Count; i++)
            {
                var tile = tiles[i];
                tile.Text = states[i].Branch;
                tile.Name = "Php" + states[i].Branch;
                tile.State = states[i].State;
                tile.Selected = states[i].Branch == Model.SelectedBranch;
                tile.Loading = states[i].Branch == Model.DownloadingBranch;
                tile.AccessibleName = "PHP " + states[i].Branch;
                tile.AccessibleDescription = states[i].State.ToString();
            }
            detail = Model.Detail(text);
            tip.SetToolTip(this, detail.Note ?? string.Empty);
            Configure(primary, detail.Primary);
            Configure(secondary, detail.Secondary);
            errors.Enabled = strict.Enabled = !blocked;
            if (theme != null) LayoutChildren();
            Invalidate();
        }

        private void Configure(FlatButton button, PhpAction action)
        {
            button.Visible = action != PhpAction.None;
            string key = action == PhpAction.Download ? (detail.Error ? "PhpRetry" : "PhpDownload") : action == PhpAction.Cancel ? "PhpCancel"
                : action == PhpAction.Use ? "PhpUse" : action == PhpAction.Keep ? "PhpKeep" : "PhpDelete";
            button.Text = button.AccessibleName = text.Get(key);
            bool strong = action == PhpAction.Download || action == PhpAction.Use || action == PhpAction.Delete;
            button.Kind = strong ? FlatButtonKind.Primary : FlatButtonKind.Default;
            button.Icon = action == PhpAction.AskDelete || action == PhpAction.Blocked ? UiIcon.Trash : (UiIcon?)null;
            // Only one download at a time; switching waits for a running server operation.
            button.Enabled = action == PhpAction.Download ? Model.DownloadingBranch == null
                : !(blocked && (action == PhpAction.Use || action == PhpAction.Delete));
            button.Muted = action == PhpAction.Blocked;
        }

        internal void ApplyLayout(UiTheme palette, double uiScale, Localizer localizer)
        {
            theme = palette;
            scale = uiScale;
            text = localizer;
            BackColor = theme.Page;
            UiFonts.ReplaceOwned(ref labelFont, 11f, scale, FontStyle.Bold);
            UiFonts.ReplaceOwned(ref titleFont, 12f, scale, FontStyle.Regular);
            UiFonts.ReplaceOwned(ref noteFont, 11f, scale, FontStyle.Regular);
            LayoutChildren();
            Invalidate();
        }

        private void LayoutChildren()
        {
            int Px(double units) => DrawHelpers.Px(units, scale);
            int padX = Px(UiLayout.PagePadXLogical), gap = Px(UiLayout.SectionGapLogical);
            int cardX = Px(UiLayout.CardPadXLogical), cardY = Px(UiLayout.CardPadYLogical);
            int width = Math.Max(100, Width - 2 * padX), label = Px(16), ring = Px(2);
            int tileH = Px(28) + 2 * ring, tileGap = Math.Max(0, Px(5) - 2 * ring);
            var states = Model.Tiles();
            int y = Px(UiLayout.PagePadYLogical), top = y;
            supportedLabelY = y += cardY;
            y = Place(0, states.Count(tile => tile.Supported), y + label + Px(1));
            oldLabelY = y += Px(4);
            y = Place(states.Count(tile => tile.Supported), states.Count, y + label + Px(1));
            versionsCard = new Rectangle(padX, top, width, y + Px(4) - top);

            detailCard = new Rectangle(padX, versionsCard.Bottom + gap, width, Px(44));
            int buttonH = Px(26), right = detailCard.Right - cardX, buttonY = detailCard.Y + (detailCard.Height - buttonH) / 2;
            foreach (var button in new[] { primary, secondary }.Where(item => IsShown(item)))
            {
                button.ApplyStyle(theme, scale, theme.Card);
                int wide = button.MeasureTextWidth() + Px(button.Icon.HasValue ? 40 : 22);
                button.Bounds = new Rectangle(right - wide, buttonY, wide, buttonH);
                right = button.Left - Px(8);
            }

            int half = (width - gap) / 2;
            errorsCard = new Rectangle(padX, detailCard.Bottom + gap, half, Px(40));
            strictCard = new Rectangle(padX + width - half, errorsCard.Y, half, errorsCard.Height);
            PlaceToggle(errors, errorsCard);
            PlaceToggle(strict, strictCard);

            void PlaceToggle(ToggleSwitch toggle, Rectangle card)
            {
                toggle.Bounds = new Rectangle(card.X + cardX - Px(2), card.Y + Px(3), card.Width - 2 * cardX + 2 * Px(2), card.Height - Px(6));
                toggle.ApplyStyle(theme, scale);
            }

            int Place(int from, int to, int startY)
            {
                int inner = width - 2 * cardX + 2 * ring, left = padX + cardX - ring;
                for (int i = from; i < to; i++)
                {
                    int column = (i - from) % Columns, row = (i - from) / Columns;
                    int x = left + column * (inner + tileGap) / Columns, next = left + (column + 1) * (inner + tileGap) / Columns;
                    tiles[i].Bounds = new Rectangle(x, startY + row * (tileH + tileGap), next - tileGap - x, tileH);
                    tiles[i].ApplyStyle(theme, scale);
                }
                int rows = (to - from + Columns - 1) / Columns;
                return startY + rows * tileH + Math.Max(0, rows - 1) * tileGap;
            }
        }

        // Visible is false for every child while the page itself is hidden.
        private bool IsShown(FlatButton button) => (ReferenceEquals(button, primary) ? detail.Primary : detail.Secondary) != PhpAction.None;

        private Rectangle DetailText()
        {
            int left = detailCard.X + DrawHelpers.Px(UiLayout.CardPadXLogical, scale);
            int right = IsShown(secondary) ? secondary.Left : IsShown(primary) ? primary.Left : detailCard.Right;
            return new Rectangle(left, detailCard.Y, Math.Max(20, right - left - DrawHelpers.Px(8, scale)), detailCard.Height);
        }

        internal void CollectTextOverflows(List<string> overflows)
        {
            if (theme == null || titleFont == null) return;
            var area = DetailText();
            UiOverflowCheck.Check(overflows, "Php.Title", detail.Title, titleFont, area.Width, noPadding: true);
            if (detail.Note != null) UiOverflowCheck.Check(overflows, "Php.Note", detail.Note, noteFont, area.Width, noPadding: true);
            if (IsShown(primary)) primary.CollectTextOverflows(overflows, "Php.Primary");
            if (IsShown(secondary)) secondary.CollectTextOverflows(overflows, "Php.Secondary");
            errors.CollectTextOverflows(overflows, "Php.Errors");
            strict.CollectTextOverflows(overflows, "Php.Strict");
            if (UiLayout.IsVerticallyClipped(errorsCard.Bottom, Height))
                overflows.Add(UiLayout.FormatVerticalClipMessage("Php.SwitchCards", errorsCard.Bottom, Height));
            if (!preview) return;
            // Previews check the longest texts of every version, not only the one on display.
            var original = Model.SelectedBranch;
            foreach (var branch in Model.Tiles().Select(tile => tile.Branch).ToArray())
            {
                Model.Select(branch);
                RefreshState();
                UiOverflowCheck.Check(overflows, "Php.Title." + branch, detail.Title, titleFont, DetailText().Width, noPadding: true);
            }
            Model.Select(original);
            RefreshState();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) LayoutChildren();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (theme == null || titleFont == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float radius = DrawHelpers.Px(8, scale), border = Math.Max(1f, (float)Math.Round(scale));
            foreach (var card in new[] { versionsCard, detailCard, errorsCard, strictCard })
                DrawHelpers.FillAndDrawRounded(g, card, radius, theme.Card, theme.Border, border);

            int left = versionsCard.X + DrawHelpers.Px(UiLayout.CardPadXLogical, scale), labelH = DrawHelpers.Px(16, scale);
            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            void Draw(string value, Font font, Rectangle bounds, Color color) =>
                TextRenderer.DrawText(g, value, font, bounds, color, flags | TextFormatFlags.VerticalCenter);
            Draw(text.Get("PhpSupported"), labelFont, new Rectangle(left, supportedLabelY, versionsCard.Width, labelH), theme.Muted);
            Draw(text.Get("PhpOld"), labelFont, new Rectangle(left, oldLabelY, versionsCard.Width, labelH), theme.Muted);

            var area = DetailText();
            int titleH = DrawHelpers.Px(18, scale), noteH = DrawHelpers.Px(16, scale);
            int top = area.Y + (area.Height - titleH - noteH) / 2;
            Draw(detail.Title, titleFont, new Rectangle(area.X, top, area.Width, titleH), theme.Text);
            var second = new Rectangle(area.X, top + titleH, area.Width, noteH);
            if (detail.Progress.HasValue)
            {
                int barH = DrawHelpers.Px(5, scale);
                var bar = new RectangleF(second.X, second.Y + (noteH - barH) / 2f, second.Width, barH);
                DrawHelpers.FillRounded(g, bar, barH / 2f, theme.BorderSubtle);
                bar.Width = bar.Width * detail.Progress.Value / 100f;
                if (bar.Width >= barH) DrawHelpers.FillRounded(g, bar, barH / 2f, theme.Accent);
            }
            else if (detail.Note != null)
                Draw(detail.Note, noteFont, second, detail.Error ? theme.Red : detail.Warning ? theme.Amber : theme.Muted);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            tip.Dispose();
            UiFonts.DisposeOwned(ref labelFont);
            UiFonts.DisposeOwned(ref titleFont);
            UiFonts.DisposeOwned(ref noteFont);
        }
    }
}
