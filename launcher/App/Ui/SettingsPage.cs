using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 Settings page: 2 columns (Ports + Appearance left, Behavior right), Web root full-width bottom, right-aligned status line.
    // No Save button: switches and selects apply immediately; ports and root apply on Enter or blur when valid.
    internal sealed class SettingsPage : Panel
    {
        private static readonly string[] ThemeValues = { "system", "light", "dark" };
        private readonly List<string> languages = new List<string> { "en", "cs" };
        private readonly string folder;
        private readonly FieldBox apachePortBox, mariaDbPortBox, rootBox;
        private readonly FlatButton browseButton;
        private readonly FlatCombo themeCombo, languageCombo;
        private readonly ToggleSwitch browserSwitch, minimizedSwitch, closeToTraySwitch, autoStartSwitch;
        private UiTheme theme;
        private double scale = 1.0;
        private Font sectionFont, labelFont, statusFont;
        private Localizer text;
        private LauncherSettings committed;
        private bool syncing;
        private Rectangle portsCardRect, lookCardRect, behavCardRect, rootCardRect, statusRect;
        private static readonly System.Diagnostics.Stopwatch statusClock = System.Diagnostics.Stopwatch.StartNew();
        private readonly StatusLine status = new StatusLine(() => statusClock.Elapsed);
        private readonly Timer statusTimer = new Timer { Interval = 100 };
        private SettingsStatusKind statusKind => status.Kind;
        private string statusText => status.Message;

        internal event Action<LauncherSettings> ApplyRequested;

        internal SettingsPage(string folder, LauncherSettings initial, Localizer localizer)
        {
            this.folder = folder;
            committed = initial.Clone();
            text = localizer;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            apachePortBox = MakeField("ApachePort", 5);
            mariaDbPortBox = MakeField("MariaDbPort", 5);
            rootBox = MakeField("DocumentRoot", 0);
            browseButton = new FlatButton { Name = "Browse", Kind = FlatButtonKind.Default };
            browseButton.Click += (_, __) => BrowseFolder();

            themeCombo = new FlatCombo { Name = "ThemeSelect" };
            languageCombo = new FlatCombo { Name = "LanguageSelect" };
            themeCombo.SelectedIndexChanged += (_, __) => OnImmediateOptionChanged();
            languageCombo.SelectedIndexChanged += (_, __) => OnImmediateOptionChanged();

            browserSwitch = MakeSwitch("OpenBrowser");
            minimizedSwitch = MakeSwitch("StartMinimized", divider: true);
            closeToTraySwitch = MakeSwitch("CloseToTray", divider: true);
            autoStartSwitch = MakeSwitch("AutoStart", divider: true);

            apachePortBox.Input.TextChanged += (_, __) => OnPortTextChanged(isApache: true);
            mariaDbPortBox.Input.TextChanged += (_, __) => OnPortTextChanged(isApache: false);
            rootBox.Input.TextChanged += (_, __) => OnRootTextChanged();
            apachePortBox.CommitRequested += (_, __) => CommitPort(isApache: true);
            mariaDbPortBox.CommitRequested += (_, __) => CommitPort(isApache: false);
            rootBox.CommitRequested += (_, __) => CommitRoot();

            Controls.AddRange(new Control[]
            {
                apachePortBox, mariaDbPortBox, rootBox, browseButton,
                themeCombo, languageCombo,
                browserSwitch, minimizedSwitch, closeToTraySwitch, autoStartSwitch
            });

            statusTimer.Tick += (_, __) =>
            {
                if (statusKind != SettingsStatusKind.None) return;
                statusTimer.Stop();
                Invalidate(statusRect);
            };
            SyncFromSettings(initial, localizer);
        }

        private FieldBox MakeField(string name, int maxLength)
        {
            var box = new FieldBox { Name = name + "Box", Text = name };
            box.Input.Name = name;
            if (maxLength > 0) box.Input.MaxLength = maxLength;
            return box;
        }

        private ToggleSwitch MakeSwitch(string name, bool divider = false)
        {
            var sw = new ToggleSwitch { Name = name, ShowTopDivider = divider };
            sw.CheckedChanged += (_, __) => OnImmediateOptionChanged();
            return sw;
        }

        internal void SyncFromSettings(LauncherSettings settings, Localizer localizer)
        {
            bool relocalize = languageCombo.Items.Count == 0 || !ReferenceEquals(text, localizer);
            syncing = true;
            try
            {
                committed = settings.Clone();
                text = localizer;
                apachePortBox.Value = settings.ApachePort.ToString(CultureInfo.InvariantCulture);
                mariaDbPortBox.Value = settings.MariaDbPort.ToString(CultureInfo.InvariantCulture);
                rootBox.Value = settings.RootDirectory;
                apachePortBox.State = FieldState.Normal;
                mariaDbPortBox.State = FieldState.Normal;
                rootBox.State = FieldState.Normal;
                if (relocalize)
                {
                    apachePortBox.Input.AccessibleName = text.Get("ApachePort");
                    mariaDbPortBox.Input.AccessibleName = text.Get("MySqlPort");
                    rootBox.Input.AccessibleName = text.Get("DocumentRoot");
                    browseButton.Text = browseButton.AccessibleName = text.Get("Browse");

                    languages.Clear();
                    languages.Add("en");
                    languages.Add("cs");
                    languageCombo.Items.Clear();
                    languageCombo.Items.Add("English");
                    languageCombo.Items.Add("Čeština");
                    if (!languages.Contains(settings.Language))
                    {
                        languages.Add(settings.Language);
                        languageCombo.Items.Add(settings.Language);
                    }
                    languageCombo.AccessibleName = text.Get("Language");

                    themeCombo.Items.Clear();
                    themeCombo.Items.Add(text.Get("SystemTheme"));
                    themeCombo.Items.Add(text.Get("LightTheme"));
                    themeCombo.Items.Add(text.Get("DarkTheme"));
                    themeCombo.AccessibleName = text.Get("Theme");

                    browserSwitch.Text = browserSwitch.AccessibleName = text.Get("OpenBrowserShort");
                    minimizedSwitch.Text = minimizedSwitch.AccessibleName = text.Get("StartMinimizedShort");
                    closeToTraySwitch.Text = closeToTraySwitch.AccessibleName = text.Get("CloseToTrayShort");
                    autoStartSwitch.Text = autoStartSwitch.AccessibleName = text.Get("AutoStartShort");
                }
                languageCombo.SelectedIndex = Math.Max(0, languages.IndexOf(settings.Language));
                themeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeValues, settings.Theme));
                browserSwitch.Checked = settings.OpenBrowser;
                minimizedSwitch.Checked = settings.StartMinimized;
                closeToTraySwitch.Checked = settings.CloseToTray;
                autoStartSwitch.Checked = settings.AutoStart;
            }
            finally { syncing = false; }
            if (relocalize && theme != null) LayoutChildren();
            if (relocalize) Invalidate();
        }

        internal void FocusPort(int serverIndex)
        {
            if (serverIndex == 0) apachePortBox.FocusAndSelect();
            else mariaDbPortBox.FocusAndSelect();
        }

        internal void SetStatus(SettingsStatusKind kind, string message)
        {
            status.Show(kind, message);
            statusTimer.Enabled = kind != SettingsStatusKind.None && kind != SettingsStatusKind.Invalid && kind != SettingsStatusKind.Busy;
            Invalidate(statusRect.IsEmpty ? ClientRectangle : statusRect);
        }

        internal void SetBusy(bool busy)
        {
            apachePortBox.Input.ReadOnly = busy;
            mariaDbPortBox.Input.ReadOnly = busy;
            rootBox.Input.ReadOnly = busy;
            browseButton.Enabled = !busy;
            themeCombo.Enabled = !busy;
            languageCombo.Enabled = !busy;
            browserSwitch.Enabled = !busy;
            minimizedSwitch.Enabled = !busy;
            closeToTraySwitch.Enabled = !busy;
            autoStartSwitch.Enabled = !busy;
        }

        internal void ApplyLayout(UiTheme palette, double uiScale, Localizer localizer)
        {
            if (ReferenceEquals(theme, palette) && scale == uiScale && ReferenceEquals(text, localizer)) return;
            theme = palette;
            scale = uiScale;
            text = localizer;
            BackColor = theme.Page;
            UiFonts.ReplaceOwned(ref sectionFont, 11f, scale, FontStyle.Bold);
            UiFonts.ReplaceOwned(ref labelFont, 12f, scale, FontStyle.Regular);
            UiFonts.ReplaceOwned(ref statusFont, 11f, scale, FontStyle.Bold);
            LayoutChildren();
            Invalidate();
        }

        private void LayoutChildren()
        {
            if (theme == null || labelFont == null || text == null) return;
            // The cards are painted on this page, not separate parent controls. Pass their actual backdrop.
            // Apply styles first so child fonts match the current scale before measuring text widths.
            apachePortBox.ApplyStyle(theme, scale, theme.Card);
            mariaDbPortBox.ApplyStyle(theme, scale, theme.Card);
            themeCombo.ApplyStyle(theme, scale, theme.Card);
            languageCombo.ApplyStyle(theme, scale, theme.Card);
            var switches = new[] { browserSwitch, minimizedSwitch, closeToTraySwitch, autoStartSwitch };
            for (int i = 0; i < switches.Length; i++)
                switches[i].ApplyStyle(theme, scale);
            rootBox.ApplyStyle(theme, scale, theme.Card);
            browseButton.ApplyStyle(theme, scale, theme.Card);

            int padX = DrawHelpers.Px(12, scale);
            int padY = DrawHelpers.Px(10, scale);
            int gap = DrawHelpers.Px(8, scale);
            int innerW = Math.Max(220, Width - padX * 2);
            int cardPadX = DrawHelpers.Px(10, scale);
            int cardPadY = DrawHelpers.Px(7, scale);
            int labH = DrawHelpers.Px(16, scale);
            int ctlH = DrawHelpers.Px(26, scale);
            int rowGap = DrawHelpers.Px(5, scale);
            int labelGap = DrawHelpers.Px(10, scale);

            // Measure real label and control widths from the active font at the current scale.
            int portMaxLabelW = Math.Max(
                UiOverflowCheck.MeasureWidth("Apache", labelFont),
                UiOverflowCheck.MeasureWidth("MariaDB", labelFont));
            int lookMaxLabelW = Math.Max(
                UiOverflowCheck.MeasureWidth(text.Get("Theme"), labelFont),
                UiOverflowCheck.MeasureWidth(text.Get("Language"), labelFont));
            int portMinFieldW = DrawHelpers.Px(54, scale);
            int comboMinW = Math.Max(DrawHelpers.Px(60, scale),
                Math.Max(themeCombo.MeasureMinWidth(scale), languageCombo.MeasureMinWidth(scale)));
            int leftMinW = cardPadX * 2 + Math.Max(portMaxLabelW + labelGap + portMinFieldW, lookMaxLabelW + labelGap + comboMinW);
            int rightMinW = cardPadX * 2;
            for (int i = 0; i < switches.Length; i++)
                rightMinW = Math.Max(rightMinW, cardPadX * 2 + switches[i].MeasureMinWidth(scale));

            UiLayout.SplitSettingsColumns(innerW, gap, leftMinW, rightMinW, out int leftW, out int rightW);
            int rightX = padX + leftW + gap;

            int smallCardH = cardPadY + labH + DrawHelpers.Px(3, scale) + ctlH + rowGap + ctlH + cardPadY;
            portsCardRect = new Rectangle(padX, padY, leftW, smallCardH);
            lookCardRect = new Rectangle(padX, portsCardRect.Bottom + gap, leftW, smallCardH);
            behavCardRect = new Rectangle(rightX, padY, rightW, lookCardRect.Bottom - padY);

            int rootCardH = cardPadY + labH + DrawHelpers.Px(3, scale) + ctlH + cardPadY;
            rootCardRect = new Rectangle(padX, lookCardRect.Bottom + gap, innerW, rootCardH);
            statusRect = new Rectangle(padX, rootCardRect.Bottom + DrawHelpers.Px(4, scale), innerW, DrawHelpers.Px(20, scale));

            // Ports controls (stacked).
            int leftInnerW = Math.Max(40, leftW - cardPadX * 2);
            int portLabelW = UiLayout.ComputeLabelColumnWidth(leftInnerW, portMaxLabelW, labelGap, portMinFieldW);
            int portFieldW = Math.Min(DrawHelpers.Px(86, scale), Math.Max(DrawHelpers.Px(44, scale), leftInnerW - portLabelW));
            int p1Y = portsCardRect.Y + cardPadY + labH + DrawHelpers.Px(3, scale);
            apachePortBox.Bounds = new Rectangle(portsCardRect.X + cardPadX + portLabelW, p1Y, portFieldW, ctlH);
            mariaDbPortBox.Bounds = new Rectangle(portsCardRect.X + cardPadX + portLabelW, p1Y + ctlH + rowGap, portFieldW, ctlH);

            // Appearance selects.
            int lookLabelW = UiLayout.ComputeLabelColumnWidth(leftInnerW, lookMaxLabelW, labelGap, comboMinW);
            int comboX = lookCardRect.X + cardPadX + lookLabelW;
            int comboW = Math.Max(DrawHelpers.Px(54, scale), lookCardRect.Right - cardPadX - comboX);
            int l1Y = lookCardRect.Y + cardPadY + labH + DrawHelpers.Px(3, scale);
            themeCombo.Bounds = new Rectangle(comboX, l1Y, comboW, ctlH);
            languageCombo.Bounds = new Rectangle(comboX, l1Y + ctlH + rowGap, comboW, ctlH);

            // Behavior switches (4 equal rows).
            int swTop = behavCardRect.Y + cardPadY + labH + DrawHelpers.Px(2, scale);
            int swAvail = behavCardRect.Bottom - cardPadY - swTop;
            int swH = Math.Max(DrawHelpers.Px(26, scale), swAvail / 4);
            for (int i = 0; i < switches.Length; i++)
                switches[i].Bounds = new Rectangle(behavCardRect.X + cardPadX, swTop + i * swH, behavCardRect.Width - cardPadX * 2, swH);

            // Document root field + Browse button.
            int browsePrefW = DrawHelpers.Px(92, scale);
            int browseW = UiLayout.ComputeButtonWidth(browsePrefW, browseButton.MeasureTextWidth(), DrawHelpers.Px(20, scale), Math.Max(browsePrefW, rootCardRect.Width / 2));
            int rY = rootCardRect.Y + cardPadY + labH + DrawHelpers.Px(3, scale);
            int rootW = Math.Max(DrawHelpers.Px(100, scale), rootCardRect.Width - cardPadX * 2 - browseW - DrawHelpers.Px(6, scale));
            rootBox.Bounds = new Rectangle(rootCardRect.X + cardPadX, rY, rootW, ctlH);
            browseButton.Bounds = new Rectangle(rootBox.Right + DrawHelpers.Px(6, scale), rY, browseW, ctlH);
        }

        internal void CollectTextOverflows(List<string> overflows)
        {
            if (theme == null || text == null || labelFont == null || sectionFont == null) return;
            int cardPadX = DrawHelpers.Px(10, scale);
            int labelPad = DrawHelpers.Px(4, scale);
            UiOverflowCheck.Check(overflows, "Settings.Heading.Ports", text.Get("Ports"), sectionFont, Math.Max(20, portsCardRect.Width - cardPadX * 2));
            UiOverflowCheck.Check(overflows, "Settings.Heading.Appearance", text.Get("Appearance"), sectionFont, Math.Max(20, lookCardRect.Width - cardPadX * 2));
            UiOverflowCheck.Check(overflows, "Settings.Heading.Behavior", text.Get("Behavior"), sectionFont, Math.Max(20, behavCardRect.Width - cardPadX * 2));
            UiOverflowCheck.Check(overflows, "Settings.Heading.WebRoot", text.Get("WebRoot"), sectionFont, Math.Max(20, rootCardRect.Width - cardPadX * 2));

            UiOverflowCheck.Check(overflows, "Settings.Label.Apache", "Apache", labelFont, Math.Max(10, apachePortBox.Left - portsCardRect.X - cardPadX - labelPad));
            UiOverflowCheck.Check(overflows, "Settings.Label.MariaDB", "MariaDB", labelFont, Math.Max(10, mariaDbPortBox.Left - portsCardRect.X - cardPadX - labelPad));
            UiOverflowCheck.Check(overflows, "Settings.Label.Theme", text.Get("Theme"), labelFont, Math.Max(10, themeCombo.Left - lookCardRect.X - cardPadX - labelPad));
            UiOverflowCheck.Check(overflows, "Settings.Label.Language", text.Get("Language"), labelFont, Math.Max(10, languageCombo.Left - lookCardRect.X - cardPadX - labelPad));

            themeCombo.CollectTextOverflows(overflows, "Settings.Combo.Theme");
            languageCombo.CollectTextOverflows(overflows, "Settings.Combo.Language");
            browserSwitch.CollectTextOverflows(overflows, "Settings.Switch.OpenBrowser");
            minimizedSwitch.CollectTextOverflows(overflows, "Settings.Switch.StartMinimized");
            closeToTraySwitch.CollectTextOverflows(overflows, "Settings.Switch.CloseToTray");
            autoStartSwitch.CollectTextOverflows(overflows, "Settings.Switch.AutoStart");
            browseButton.CollectTextOverflows(overflows, "Settings.Button.Browse");

            if (statusKind != SettingsStatusKind.None && !string.IsNullOrEmpty(statusText))
            {
                var activeFont = statusKind == SettingsStatusKind.Busy ? labelFont : statusFont;
                int iconReserve = (statusKind == SettingsStatusKind.Applied || statusKind == SettingsStatusKind.Valid)
                    ? DrawHelpers.Px(13, scale) + DrawHelpers.Px(4, scale)
                    : 0;
                UiOverflowCheck.Check(overflows, "Settings.Status", statusText, activeFont, Math.Max(0, statusRect.Width - iconReserve), noPadding: true);
            }
            if (UiLayout.IsVerticallyClipped(statusRect.Bottom, Height))
                overflows.Add(UiLayout.FormatVerticalClipMessage("Settings.Status", statusRect.Bottom, Height));
        }

        private void OnImmediateOptionChanged()
        {
            if (syncing) return;
            if (themeCombo.SelectedIndex < 0 || languageCombo.SelectedIndex < 0) return;
            var next = committed.Clone();
            next.Theme = ThemeValues[themeCombo.SelectedIndex];
            next.Language = languages[languageCombo.SelectedIndex];
            next.OpenBrowser = browserSwitch.Checked;
            next.StartMinimized = minimizedSwitch.Checked;
            next.CloseToTray = closeToTraySwitch.Checked;
            next.AutoStart = autoStartSwitch.Checked;
            if (SameSettings(committed, next)) return;
            committed = next.Clone();
            ApplyRequested?.Invoke(next);
        }

        private void OnPortTextChanged(bool isApache)
        {
            if (syncing) return;
            var box = isApache ? apachePortBox : mariaDbPortBox;
            int other = isApache ? committed.MariaDbPort : committed.ApachePort;
            string otherName = isApache ? "MariaDB" : "Apache";
            string error = ValidateSinglePort(box.Value, other, otherName, out int port);
            if (error != null)
            {
                box.State = FieldState.Invalid;
                SetStatus(SettingsStatusKind.Invalid, error);
                return;
            }
            int current = isApache ? committed.ApachePort : committed.MariaDbPort;
            if (port != current)
            {
                box.State = FieldState.Valid;
                SetStatus(SettingsStatusKind.Valid, text.Get("ValidChange"));
            }
            else
            {
                box.State = FieldState.Normal;
                if (statusKind == SettingsStatusKind.Valid || statusKind == SettingsStatusKind.Invalid)
                    SetStatus(SettingsStatusKind.None, string.Empty);
            }
        }

        private void CommitPort(bool isApache)
        {
            if (syncing) return;
            var box = isApache ? apachePortBox : mariaDbPortBox;
            int other = isApache ? committed.MariaDbPort : committed.ApachePort;
            string otherName = isApache ? "MariaDB" : "Apache";
            string error = ValidateSinglePort(box.Value, other, otherName, out int port);
            if (error != null)
            {
                box.State = FieldState.Invalid;
                SetStatus(SettingsStatusKind.Invalid, error);
                return;
            }
            box.State = FieldState.Normal;
            int current = isApache ? committed.ApachePort : committed.MariaDbPort;
            if (port == current)
            {
                if (statusKind == SettingsStatusKind.Valid || statusKind == SettingsStatusKind.Invalid)
                    SetStatus(SettingsStatusKind.None, string.Empty);
                return;
            }
            syncing = true;
            box.Value = port.ToString(CultureInfo.InvariantCulture);
            syncing = false;
            var next = committed.Clone();
            if (isApache) next.ApachePort = port;
            else next.MariaDbPort = port;
            committed = next.Clone();
            ApplyRequested?.Invoke(next);
        }

        private void OnRootTextChanged()
        {
            if (syncing) return;
            if (!Configuration.TryStoreExistingRoot(folder, rootBox.Value, out string stored, out var validation))
            {
                rootBox.State = FieldState.Invalid;
                SetStatus(SettingsStatusKind.Invalid, WebRootValidator.FormatError(validation, text));
                return;
            }
            if (!string.Equals(Configuration.ResolveRoot(folder, stored), Configuration.ResolveRoot(folder, committed.RootDirectory), StringComparison.OrdinalIgnoreCase))
            {
                rootBox.State = FieldState.Valid;
                SetStatus(SettingsStatusKind.Valid, text.Get("ValidChange"));
            }
            else
            {
                rootBox.State = FieldState.Normal;
                if (statusKind == SettingsStatusKind.Valid || statusKind == SettingsStatusKind.Invalid)
                    SetStatus(SettingsStatusKind.None, string.Empty);
            }
        }

        private void CommitRoot()
        {
            if (syncing) return;
            if (!Configuration.TryStoreExistingRoot(folder, rootBox.Value, out string stored, out var validation))
            {
                rootBox.State = FieldState.Invalid;
                SetStatus(SettingsStatusKind.Invalid, WebRootValidator.FormatError(validation, text));
                return;
            }
            rootBox.State = FieldState.Normal;
            if (string.Equals(Configuration.ResolveRoot(folder, stored), Configuration.ResolveRoot(folder, committed.RootDirectory), StringComparison.OrdinalIgnoreCase))
            {
                if (statusKind == SettingsStatusKind.Valid || statusKind == SettingsStatusKind.Invalid)
                    SetStatus(SettingsStatusKind.None, string.Empty);
                return;
            }
            syncing = true;
            rootBox.Value = stored;
            syncing = false;
            var next = committed.Clone();
            next.RootDirectory = stored;
            committed = next.Clone();
            ApplyRequested?.Invoke(next);
        }

        private void BrowseFolder()
        {
            using (var picker = new FolderBrowserDialog
            {
                Description = text.Get("DocumentRoot"),
                SelectedPath = WebRootValidator.InitialBrowseFolder(folder, rootBox.Value, System.IO.Directory.Exists)
            })
            {
                if (picker.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    rootBox.Value = Configuration.StoreRoot(folder, picker.SelectedPath);
                    CommitRoot();
                }
            }
        }

        private string ValidateSinglePort(string raw, int otherPort, string otherName, out int port)
        {
            port = 0;
            var trimmed = (raw ?? string.Empty).Trim();
            if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
                return text.Get("PortRangeShort");
            if (port == otherPort)
                return text.Format("PortDuplicate", otherName);
            return null;
        }

        private static bool SameSettings(LauncherSettings a, LauncherSettings b) =>
            a.ApachePort == b.ApachePort && a.MariaDbPort == b.MariaDbPort &&
            string.Equals(a.RootDirectory, b.RootDirectory, StringComparison.Ordinal) &&
            a.Language == b.Language && a.Theme == b.Theme &&
            a.OpenBrowser == b.OpenBrowser && a.StartMinimized == b.StartMinimized &&
            a.CloseToTray == b.CloseToTray && a.AutoStart == b.AutoStart;

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) LayoutChildren();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (theme == null || text == null || sectionFont == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float r = DrawHelpers.Px(8, scale);
            float bw = Math.Max(1f, (float)Math.Round(scale));
            int cardPadX = DrawHelpers.Px(10, scale);
            int cardPadY = DrawHelpers.Px(7, scale);
            int labH = DrawHelpers.Px(16, scale);

            DrawCard(portsCardRect, text.Get("Ports"));
            DrawCard(lookCardRect, text.Get("Appearance"));
            DrawCard(behavCardRect, text.Get("Behavior"));
            DrawCard(rootCardRect, text.Get("WebRoot"));

            // Field labels inside Ports & Appearance cards.
            DrawRowLabel(portsCardRect.X + cardPadX, apachePortBox.Top, apachePortBox.Left - portsCardRect.X - cardPadX, apachePortBox.Height, "Apache");
            DrawRowLabel(portsCardRect.X + cardPadX, mariaDbPortBox.Top, mariaDbPortBox.Left - portsCardRect.X - cardPadX, mariaDbPortBox.Height, "MariaDB");
            DrawRowLabel(lookCardRect.X + cardPadX, themeCombo.Top, themeCombo.Left - lookCardRect.X - cardPadX, themeCombo.Height, text.Get("Theme"));
            DrawRowLabel(lookCardRect.X + cardPadX, languageCombo.Top, languageCombo.Left - lookCardRect.X - cardPadX, languageCombo.Height, text.Get("Language"));

            // Right-aligned status line.
            if (statusKind != SettingsStatusKind.None && !string.IsNullOrEmpty(statusText))
            {
                Color fg = statusKind == SettingsStatusKind.Error || statusKind == SettingsStatusKind.Invalid ? theme.Red
                    : statusKind == SettingsStatusKind.Busy ? theme.Muted
                    : theme.Green;
                var activeFont = statusKind == SettingsStatusKind.Busy ? labelFont : statusFont;
                var measured = TextRenderer.MeasureText(statusText, activeFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                int textW = Math.Min(measured.Width + 2, statusRect.Width);
                int textX = statusRect.Right - textW;
                TextRenderer.DrawText(g, statusText, activeFont, new Rectangle(textX, statusRect.Y, textW, statusRect.Height), fg,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (statusKind == SettingsStatusKind.Applied || statusKind == SettingsStatusKind.Valid)
                {
                    int icoSz = DrawHelpers.Px(13, scale);
                    int icoX = textX - icoSz - DrawHelpers.Px(4, scale);
                    if (icoX >= statusRect.X)
                        SvgIcons.Draw(g, UiIcon.Check, new RectangleF(icoX, statusRect.Y + (statusRect.Height - icoSz) / 2f, icoSz, icoSz), fg, 2f);
                }
            }

            void DrawCard(Rectangle rect, string heading)
            {
                DrawHelpers.FillAndDrawRounded(g, rect, r, theme.Card, theme.Border, bw);
                TextRenderer.DrawText(g, heading, sectionFont,
                    new Rectangle(rect.X + cardPadX, rect.Y + cardPadY, Math.Max(20, rect.Width - cardPadX * 2), labH),
                    theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            void DrawRowLabel(int x, int y, int w, int h, string caption)
            {
                TextRenderer.DrawText(g, caption, labelFont, new Rectangle(x, y, Math.Max(10, w - DrawHelpers.Px(4, scale)), h), theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                statusTimer.Dispose();
                UiFonts.DisposeOwned(ref sectionFont);
                UiFonts.DisposeOwned(ref labelFont);
                UiFonts.DisposeOwned(ref statusFont);
            }
        }
    }
}
