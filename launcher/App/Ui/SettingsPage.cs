using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 Settings page: 2 columns (Ports + Appearance left, Behavior right), Web root full-width bottom.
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
        private Font sectionFont, labelFont;
        private Localizer text;
        private LauncherSettings committed;
        private LauncherSettings saved;
        private bool syncing, inputBlocked;
        private FieldBox applyingField;
        private readonly Dictionary<FieldBox, string> rejected = new Dictionary<FieldBox, string>();
        private readonly ToolTip rejectedHints = new ToolTip();
        private Rectangle portsCardRect, lookCardRect, behavCardRect, rootCardRect;

        internal event Action<LauncherSettings> ApplyRequested;
        internal event Action<SettingsStatusKind, string> StatusChanged;
        internal event Action EditCorrected;
        internal event Action<ServerKind> PortFieldChanged;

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
            apachePortBox.CommitRequested += leaving => CommitPort(isApache: true, leavingField: leaving);
            mariaDbPortBox.CommitRequested += leaving => CommitPort(isApache: false, leavingField: leaving);
            rootBox.CommitRequested += leaving => CommitRoot(leaving);

            Controls.AddRange(new Control[]
            {
                apachePortBox, mariaDbPortBox, rootBox, browseButton,
                themeCombo, languageCombo,
                browserSwitch, minimizedSwitch, closeToTraySwitch, autoStartSwitch
            });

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

        internal bool SyncAfterApplyFailure(LauncherSettings settings, Localizer localizer, bool sameVisit,
            bool savedBeforeFailure, string message)
        {
            // If saved, the failed value is still displayed even after blur. Otherwise retain it only in the active edit.
            var field = applyingField;
            bool retained = sameVisit && field != null && (savedBeforeFailure || field.Input.Focused);
            if (retained)
            {
                rejected[field] = field.Value;
                rejectedHints.SetToolTip(field.Input, message);
            }
            SyncFromSettings(settings, localizer);
            return retained;
        }

        internal void SyncFromSettings(LauncherSettings settings, Localizer localizer)
        {
            bool relocalize = languageCombo.Items.Count == 0 || !ReferenceEquals(text, localizer);
            syncing = true;
            try
            {
                saved = settings.Clone();
                committed = settings.Clone();
                text = localizer;
                SyncField(apachePortBox, SavedPort(isApache: true));
                SyncField(mariaDbPortBox, SavedPort(isApache: false));
                SyncField(rootBox, saved.RootDirectory);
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
                SyncImmediateOptions();
            }
            finally { syncing = false; }
            if (relocalize && theme != null) LayoutChildren();
            if (relocalize) Invalidate();

            void SyncField(FieldBox field, string value)
            {
                if (rejected.ContainsKey(field)) field.State = FieldState.Invalid;
                else
                {
                    field.Value = value;
                    field.State = FieldState.Normal;
                }
            }
        }

        private void SyncImmediateOptions()
        {
            languageCombo.SelectedIndex = Math.Max(0, languages.IndexOf(committed.Language));
            themeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeValues, committed.Theme));
            browserSwitch.Checked = committed.OpenBrowser;
            minimizedSwitch.Checked = committed.StartMinimized;
            closeToTraySwitch.Checked = committed.CloseToTray;
            autoStartSwitch.Checked = committed.AutoStart;
        }

        internal void FocusPort(int serverIndex)
        {
            if (serverIndex == 0) apachePortBox.FocusAndSelect();
            else mariaDbPortBox.FocusAndSelect();
        }

        private void SetStatus(SettingsStatusKind kind, string message) => StatusChanged?.Invoke(kind, message);

        // An operation serializes requests, not painting or focus. Ignore concurrent input at the event boundary.
        internal void SetInputBlocked(bool blocked) => inputBlocked = blocked;

        internal void ApplyLayout(UiTheme palette, double uiScale, Localizer localizer)
        {
            if (ReferenceEquals(theme, palette) && scale == uiScale && ReferenceEquals(text, localizer)) return;
            theme = palette;
            scale = uiScale;
            text = localizer;
            BackColor = theme.Page;
            UiFonts.ReplaceOwned(ref sectionFont, 11f, scale, FontStyle.Bold);
            UiFonts.ReplaceOwned(ref labelFont, 12f, scale, FontStyle.Regular);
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

            int padX = DrawHelpers.Px(UiLayout.PagePadXLogical, scale);
            int padY = DrawHelpers.Px(UiLayout.PagePadYLogical, scale);
            int gap = DrawHelpers.Px(UiLayout.SectionGapLogical, scale);
            int innerW = Math.Max(220, Width - padX * 2);
            int cardPadX = DrawHelpers.Px(UiLayout.CardPadXLogical, scale);
            int cardPadY = DrawHelpers.Px(UiLayout.CardPadYLogical, scale);
            int labH = DrawHelpers.Px(16, scale);
            int ctlH = DrawHelpers.Px(26, scale);
            int rowGap = DrawHelpers.Px(UiLayout.SettingsRowGapLogical, scale);
            int labelGap = DrawHelpers.Px(UiLayout.SettingsLabelGapLogical, scale);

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

            int headGap = DrawHelpers.Px(UiLayout.SettingsHeadingGapLogical, scale);
            int smallCardH = cardPadY + labH + headGap + ctlH + rowGap + ctlH + cardPadY;
            portsCardRect = new Rectangle(padX, padY, leftW, smallCardH);
            lookCardRect = new Rectangle(padX, portsCardRect.Bottom + gap, leftW, smallCardH);
            behavCardRect = new Rectangle(rightX, padY, rightW, lookCardRect.Bottom - padY);

            int rootCardH = cardPadY + labH + headGap + ctlH + cardPadY;
            rootCardRect = new Rectangle(padX, lookCardRect.Bottom + gap, innerW, rootCardH);

            // Ports controls (stacked).
            int leftInnerW = Math.Max(40, leftW - cardPadX * 2);
            int portLabelW = UiLayout.ComputeLabelColumnWidth(leftInnerW, portMaxLabelW, labelGap, portMinFieldW);
            int portFieldW = Math.Min(DrawHelpers.Px(86, scale), Math.Max(DrawHelpers.Px(44, scale), leftInnerW - portLabelW));
            int p1Y = portsCardRect.Y + cardPadY + labH + headGap;
            apachePortBox.Bounds = new Rectangle(portsCardRect.X + cardPadX + portLabelW, p1Y, portFieldW, ctlH);
            mariaDbPortBox.Bounds = new Rectangle(portsCardRect.X + cardPadX + portLabelW, p1Y + ctlH + rowGap, portFieldW, ctlH);

            // Appearance selects.
            int lookLabelW = UiLayout.ComputeLabelColumnWidth(leftInnerW, lookMaxLabelW, labelGap, comboMinW);
            int comboX = lookCardRect.X + cardPadX + lookLabelW;
            int comboW = Math.Max(DrawHelpers.Px(54, scale), lookCardRect.Right - cardPadX - comboX);
            int l1Y = lookCardRect.Y + cardPadY + labH + headGap;
            themeCombo.Bounds = new Rectangle(comboX, l1Y, comboW, ctlH);
            languageCombo.Bounds = new Rectangle(comboX, l1Y + ctlH + rowGap, comboW, ctlH);

            // Behavior switches (4 equal rows).
            int swTop = behavCardRect.Y + cardPadY + labH + headGap;
            int swAvail = behavCardRect.Bottom - cardPadY - swTop;
            int swH = Math.Max(DrawHelpers.Px(26, scale), swAvail / 4);
            for (int i = 0; i < switches.Length; i++)
                switches[i].Bounds = new Rectangle(behavCardRect.X + cardPadX, swTop + i * swH, behavCardRect.Width - cardPadX * 2, swH);

            // Document root field + Browse button.
            int browsePrefW = DrawHelpers.Px(92, scale);
            int browseW = UiLayout.ComputeButtonWidth(browsePrefW, browseButton.MeasureTextWidth(), DrawHelpers.Px(20, scale), Math.Max(browsePrefW, rootCardRect.Width / 2));
            int rY = rootCardRect.Y + cardPadY + labH + headGap;
            int rootW = Math.Max(DrawHelpers.Px(100, scale), rootCardRect.Width - cardPadX * 2 - browseW - DrawHelpers.Px(6, scale));
            rootBox.Bounds = new Rectangle(rootCardRect.X + cardPadX, rY, rootW, ctlH);
            browseButton.Bounds = new Rectangle(rootBox.Right + DrawHelpers.Px(6, scale), rY, browseW, ctlH);
        }

        internal void CollectTextOverflows(List<string> overflows)
        {
            if (theme == null || text == null || labelFont == null || sectionFont == null) return;
            int cardPadX = DrawHelpers.Px(UiLayout.CardPadXLogical, scale);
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

            if (UiLayout.IsVerticallyClipped(rootCardRect.Bottom, Height))
                overflows.Add(UiLayout.FormatVerticalClipMessage("Settings.WebRoot", rootCardRect.Bottom, Height));
        }

        private void OnImmediateOptionChanged()
        {
            if (syncing) return;
            if (inputBlocked)
            {
                syncing = true;
                try { SyncImmediateOptions(); }
                finally { syncing = false; }
                return;
            }
            if (themeCombo.SelectedIndex < 0 || languageCombo.SelectedIndex < 0) return;
            var next = committed.Clone();
            next.Theme = ThemeValues[themeCombo.SelectedIndex];
            next.Language = languages[languageCombo.SelectedIndex];
            next.OpenBrowser = browserSwitch.Checked;
            next.StartMinimized = minimizedSwitch.Checked;
            next.CloseToTray = closeToTraySwitch.Checked;
            next.AutoStart = autoStartSwitch.Checked;
            if (SameSettings(committed, next)) return;
            RequestApply(next, field: null);
        }

        private void RequestApply(LauncherSettings next, FieldBox field)
        {
            applyingField = field;
            committed = next.Clone();
            ApplyRequested?.Invoke(next);
        }

        private void OnPortTextChanged(bool isApache)
        {
            var box = isApache ? apachePortBox : mariaDbPortBox;
            if (IgnoreTextChange(box, (isApache ? committed.ApachePort : committed.MariaDbPort).ToString(CultureInfo.InvariantCulture))) return;
            int other = isApache ? committed.MariaDbPort : committed.ApachePort;
            string otherName = isApache ? "MariaDB" : "Apache";
            string error = ValidateSinglePort(box.Value, other, otherName, out int port);
            if (error != null)
            {
                HandleInvalid(box, leavingField: false, savedValue: null, error);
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
                EditCorrected?.Invoke();
                PortFieldChanged?.Invoke(isApache ? ServerKind.Apache : ServerKind.MariaDb);
            }
        }

        private void CommitPort(bool isApache, bool leavingField)
        {
            var box = isApache ? apachePortBox : mariaDbPortBox;
            if (IgnoreCommit(box, leavingField, SavedPort(isApache))) return;
            int other = isApache ? committed.MariaDbPort : committed.ApachePort;
            string otherName = isApache ? "MariaDB" : "Apache";
            string error = ValidateSinglePort(box.Value, other, otherName, out int port);
            if (error != null)
            {
                HandleInvalid(box, leavingField, SavedPort(isApache), error);
                return;
            }
            box.State = FieldState.Normal;
            int current = isApache ? committed.ApachePort : committed.MariaDbPort;
            if (port == current)
            {
                EditCorrected?.Invoke();
                PortFieldChanged?.Invoke(isApache ? ServerKind.Apache : ServerKind.MariaDb);
                return;
            }
            syncing = true;
            box.Value = port.ToString(CultureInfo.InvariantCulture);
            syncing = false;
            var next = committed.Clone();
            if (isApache) next.ApachePort = port;
            else next.MariaDbPort = port;
            RequestApply(next, box);
        }

        private void OnRootTextChanged()
        {
            if (IgnoreTextChange(rootBox, committed.RootDirectory)) return;
            if (!Configuration.TryStoreExistingRoot(folder, rootBox.Value, out string stored, out var validation))
            {
                HandleInvalid(rootBox, leavingField: false, savedValue: null, WebRootValidator.FormatError(validation, text));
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
                EditCorrected?.Invoke();
            }
        }

        private void CommitRoot(bool leavingField = false)
        {
            if (IgnoreCommit(rootBox, leavingField, saved.RootDirectory)) return;
            if (!Configuration.TryStoreExistingRoot(folder, rootBox.Value, out string stored, out var validation))
            {
                HandleInvalid(rootBox, leavingField, saved.RootDirectory, WebRootValidator.FormatError(validation, text));
                return;
            }
            rootBox.State = FieldState.Normal;
            if (string.Equals(Configuration.ResolveRoot(folder, stored), Configuration.ResolveRoot(folder, committed.RootDirectory), StringComparison.OrdinalIgnoreCase))
            {
                EditCorrected?.Invoke();
                return;
            }
            syncing = true;
            rootBox.Value = stored;
            syncing = false;
            var next = committed.Clone();
            next.RootDirectory = stored;
            RequestApply(next, rootBox);
        }

        private bool IgnoreTextChange(FieldBox box, string proposedValue)
        {
            if (syncing) return true;
            if (inputBlocked)
            {
                SetFieldValue(box, rejected.TryGetValue(box, out string value) ? value : proposedValue);
                return true;
            }
            ClearRejection(box);
            return false;
        }

        private bool IgnoreCommit(FieldBox box, bool leavingField, string savedValue)
        {
            if (syncing) return true;
            if (rejected.ContainsKey(box))
            {
                // Blur can revert an unsaved edit. A post-save restart failure is still relevant
                // as long as the committed value is displayed, so only navigation or editing clears it.
                if (leavingField && !string.Equals(box.Value, savedValue, StringComparison.Ordinal))
                    RestoreRejectedField(box, savedValue);
                return true;
            }
            // Navigation must still restore already-invalid input even during an operation.
            return inputBlocked && !(leavingField && box.State == FieldState.Invalid);
        }

        private void SetFieldValue(FieldBox box, string value)
        {
            syncing = true;
            try { box.Value = value; }
            finally { syncing = false; }
        }

        private void ClearRejection(FieldBox box)
        {
            if (!rejected.Remove(box)) return;
            rejectedHints.SetToolTip(box.Input, null);
            EditCorrected?.Invoke();
            if (ReferenceEquals(box, apachePortBox)) PortFieldChanged?.Invoke(ServerKind.Apache);
            else if (ReferenceEquals(box, mariaDbPortBox)) PortFieldChanged?.Invoke(ServerKind.MariaDb);
        }

        private void RestoreRejectedField(FieldBox box, string savedValue)
        {
            SetFieldValue(box, savedValue);
            box.State = FieldState.Normal;
            ClearRejection(box);
        }

        internal void RevertInvalidFields()
        {
            Revert(apachePortBox, SavedPort(isApache: true), () => CommitPort(isApache: true, leavingField: true));
            Revert(mariaDbPortBox, SavedPort(isApache: false), () => CommitPort(isApache: false, leavingField: true));
            Revert(rootBox, saved.RootDirectory, () => CommitRoot(leavingField: true));

            void Revert(FieldBox box, string value, Action leave)
            {
                if (rejected.ContainsKey(box)) RestoreRejectedField(box, value);
                else if (box.State == FieldState.Invalid) leave();
            }
        }

        private string SavedPort(bool isApache) => (isApache ? saved.ApachePort : saved.MariaDbPort).ToString(CultureInfo.InvariantCulture);

        private void HandleInvalid(FieldBox box, bool leavingField, string savedValue, string error)
        {
            var edit = InvalidFieldEdit.Decide(leavingField, savedValue, error, savedText => text.Format("InvalidValueRestored", savedText));
            if (edit.RestoredValue == null) box.State = FieldState.Invalid;
            else
            {
                syncing = true;
                try { box.Value = edit.RestoredValue; box.State = FieldState.Normal; }
                finally { syncing = false; }
            }
            SetStatus(edit.Kind, edit.Message);
        }

        private void BrowseFolder()
        {
            if (inputBlocked) return;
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
            int cardPadX = DrawHelpers.Px(UiLayout.CardPadXLogical, scale);
            int cardPadY = DrawHelpers.Px(UiLayout.CardPadYLogical, scale);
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
                rejectedHints.Dispose();
                UiFonts.DisposeOwned(ref sectionFont);
                UiFonts.DisposeOwned(ref labelFont);
            }
        }
    }
}
