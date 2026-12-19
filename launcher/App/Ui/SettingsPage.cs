using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using Timer = System.Windows.Forms.Timer;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 Settings page: 2 columns (Ports + Appearance left, Behavior right), Web root full-width bottom.
    // Ports require confirmation; the remaining settings keep their auto-apply behavior.
    internal sealed class SettingsPage : Panel
    {
        private static readonly string[] ThemeValues = { "system", "light", "dark" };
        private readonly List<string> languages = new List<string> { "en", "cs" };
        private readonly string folder;
        private readonly IFolderPicker folderPicker;
        private readonly FieldBox apachePortBox, mariaDbPortBox, rootBox;
        private readonly FlatButton browseButton, apacheConfirm, mariaDbConfirm;
        private readonly FlatCombo themeCombo, languageCombo;
        private readonly ToggleSwitch browserSwitch, minimizedSwitch, minimizeToTraySwitch, closeToTraySwitch, autoStartSwitch;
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
        private readonly ToolTip confirmHints = new ToolTip();
        private Rectangle portsCardRect, lookCardRect, behavCardRect, rootCardRect;

        internal event Action<LauncherSettings, string> ApplyRequested;
        internal event Action<SettingsStatusKind, string, ServerKind?> StatusChanged;
        internal event Action<ServerKind> PortDraftStarted;
        internal event Action EditCorrected;
        internal event Action<ServerKind> PortFieldChanged;
        internal event Action<ServerKind, string, bool> PortProbeMessageChanged;

        private readonly Func<ServerKind, int, PortProbeResult> probePort;
        private readonly Action<string> probeLog;
        private readonly PortWatch[] portWatches;
        private bool probesStopped, probeErrorLogged;

        private sealed class PortWatch
        {
            internal readonly Timer Timer = new Timer();
            internal CancellationTokenSource Cancellation;
            internal long Sequence;
            internal ServerStatus Status;
            internal int ServicePort;
            internal string Conflict, ObservedConflict;
            internal bool AwaitingDraftVerdict;
        }

        internal SettingsPage(string folder, LauncherSettings initial, Localizer localizer, IFolderPicker folderPicker,
            Func<ServerKind, int, PortProbeResult> probePort, Action<string> probeLog)
        {
            this.folder = folder;
            this.folderPicker = folderPicker;
            this.probePort = probePort;
            this.probeLog = probeLog;
            portWatches = new[] { new PortWatch(), new PortWatch() };
            portWatches[0].Timer.Tick += (_, __) => ProbeField(ServerKind.Apache);
            portWatches[1].Timer.Tick += (_, __) => ProbeField(ServerKind.MariaDb);
            committed = initial.Clone();
            text = localizer;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            apachePortBox = MakeField("ApachePort", 5);
            mariaDbPortBox = MakeField("MariaDbPort", 5);
            apacheConfirm = MakePortConfirm(apachePortBox, ServerKind.Apache);
            mariaDbConfirm = MakePortConfirm(mariaDbPortBox, ServerKind.MariaDb);
            rootBox = MakeField("DocumentRoot", 0);
            browseButton = new FlatButton { Name = "Browse", Kind = FlatButtonKind.Default };
            browseButton.Click += (_, __) => BrowseFolder();

            themeCombo = new FlatCombo { Name = "ThemeSelect" };
            languageCombo = new FlatCombo { Name = "LanguageSelect" };
            themeCombo.SelectedIndexChanged += (_, __) => OnImmediateOptionChanged();
            languageCombo.SelectedIndexChanged += (_, __) => OnImmediateOptionChanged();

            browserSwitch = MakeSwitch("OpenBrowser", divider: true);
            minimizedSwitch = MakeSwitch("StartMinimized");
            minimizeToTraySwitch = MakeSwitch("MinimizeToTray", divider: true);
            closeToTraySwitch = MakeSwitch("CloseToTray", divider: true);
            autoStartSwitch = MakeSwitch("AutoStart", divider: true);

            apachePortBox.Input.TextChanged += (_, __) => OnPortTextChanged(isApache: true);
            mariaDbPortBox.Input.TextChanged += (_, __) => OnPortTextChanged(isApache: false);
            rootBox.Input.TextChanged += (_, __) => OnRootTextChanged();
            rootBox.CommitRequested += leaving => CommitRoot(leaving);

            Controls.AddRange(new Control[]
            {
                apachePortBox, apacheConfirm, mariaDbPortBox, mariaDbConfirm, rootBox, browseButton,
                themeCombo, languageCombo,
                minimizedSwitch, minimizeToTraySwitch, closeToTraySwitch, browserSwitch, autoStartSwitch
            });

            SyncFromSettings(initial, localizer);
        }

        private FieldBox MakeField(string name, int maxLength)
        {
            var box = new FieldBox(revertInvalidOnLostFocus: maxLength == 0) { Name = name + "Box", Text = name };
            box.Input.Name = name;
            if (maxLength > 0) box.Input.MaxLength = maxLength;
            return box;
        }

        private FlatButton MakePortConfirm(FieldBox box, ServerKind service)
        {
            var button = new FlatButton
            {
                Name = box.Name + "Confirm", Kind = FlatButtonKind.Outline, Icon = UiIcon.Check,
                DrawText = false, Enabled = false
            };
            box.CommitRequested += leaving =>
            {
                if (leaving) LeavePort(service, PortExit(box.Input, button));
                else ConfirmPort(service);
            };
            button.Click += (_, __) => ConfirmPort(service);
            button.Leave += (_, __) => LeavePort(service, PortExit(button, box.Input));
            return button;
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
                    string confirmPort = text.Get("ConfirmPort");
                    // The native button accessibility proxy can read the HWND caption rather
                    // than the managed AccessibleName. DrawText stays false for the icon.
                    apacheConfirm.Text = apacheConfirm.AccessibleName = confirmPort;
                    mariaDbConfirm.Text = mariaDbConfirm.AccessibleName = confirmPort;
                    confirmHints.SetToolTip(apacheConfirm, confirmPort);
                    confirmHints.SetToolTip(mariaDbConfirm, confirmPort);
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
                    minimizedSwitch.Text = minimizedSwitch.AccessibleName = text.Get("StartMinimized");
                    minimizeToTraySwitch.Text = minimizeToTraySwitch.AccessibleName = text.Get("MinimizeToTray");
                    closeToTraySwitch.Text = closeToTraySwitch.AccessibleName = text.Get("CloseToTray");
                    autoStartSwitch.Text = autoStartSwitch.AccessibleName = text.Get("AutoStartShort");
                }
                SyncImmediateOptions();
            }
            finally { syncing = false; }
            UpdatePortConfirmButtons();
            if (relocalize && theme != null) LayoutChildren();
            if (relocalize) Invalidate();
            RefreshPortProbes();

            void SyncField(FieldBox field, string value)
            {
                if (rejected.ContainsKey(field)) field.State = FieldState.Invalid;
                else
                {
                    field.Value = value;
                    field.State = FieldState.Normal;
                }
                if (field == apachePortBox || field == mariaDbPortBox)
                {
                    var service = field == apachePortBox ? ServerKind.Apache : ServerKind.MariaDb;
                    portWatches[(int)service].AwaitingDraftVerdict = false;
                    PublishPortConflict(service, null);
                }
            }
        }

        private void SyncImmediateOptions()
        {
            languageCombo.SelectedIndex = Math.Max(0, languages.IndexOf(committed.Language));
            themeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeValues, committed.Theme));
            browserSwitch.Checked = committed.OpenBrowser;
            minimizedSwitch.Checked = committed.StartMinimized;
            minimizeToTraySwitch.Checked = committed.MinimizeToTray;
            closeToTraySwitch.Checked = committed.CloseToTray;
            autoStartSwitch.Checked = committed.AutoStart;
        }

        internal void FocusPort(int serverIndex)
        {
            if (serverIndex == 0) apachePortBox.FocusAndSelect();
            else mariaDbPortBox.FocusAndSelect();
        }

        private void SetStatus(SettingsStatusKind kind, string message, ServerKind? service = null) => StatusChanged?.Invoke(kind, message, service);

        // An operation serializes requests, not painting or focus. Ignore concurrent input at the event boundary.
        internal void SetInputBlocked(bool blocked)
        {
            if (inputBlocked == blocked) return;
            inputBlocked = blocked;
            UpdatePortConfirmButtons();
            RefreshPortProbes();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible && portWatches != null)
            {
                PublishPortConflict(ServerKind.Apache, null);
                PublishPortConflict(ServerKind.MariaDb, null);
            }
            RefreshPortProbes();
        }

        internal void StopPortProbes()
        {
            probesStopped = true;
            RefreshPortProbes();
        }

        internal void SetPortServiceState(ServerKind service, ServerStatus status, int port, string conflict)
        {
            var watch = portWatches[(int)service];
            if (watch.Status == status && watch.ServicePort == port && watch.Conflict == conflict) return;
            watch.Status = status;
            watch.ServicePort = port;
            watch.Conflict = conflict;
            RefreshPortProbe(service);
        }

        private bool ProbesActive => !probesStopped && probePort != null && !inputBlocked && Visible && IsHandleCreated;
        private FieldBox PortBox(ServerKind service) => service == ServerKind.Apache ? apachePortBox : mariaDbPortBox;
        private FlatButton PortConfirmButton(ServerKind service) => service == ServerKind.Apache ? apacheConfirm : mariaDbConfirm;

        private void UpdatePortConfirmButtons()
        {
            foreach (var service in new[] { ServerKind.Apache, ServerKind.MariaDb })
            {
                var box = PortBox(service);
                PortConfirmButton(service).Enabled = !inputBlocked && !rejected.ContainsKey(box) && Candidate(service, box.Value).CanConfirm;
            }
        }

        private PortFieldCandidate Candidate(ServerKind service, string raw) => service == ServerKind.Apache
            ? new PortFieldCandidate(raw, saved.ApachePort, committed.MariaDbPort)
            : new PortFieldCandidate(raw, saved.MariaDbPort, committed.ApachePort);

        private void RefreshPortProbes()
        {
            if (portWatches == null || saved == null) return;
            RefreshPortProbe(ServerKind.Apache);
            RefreshPortProbe(ServerKind.MariaDb);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RefreshPortProbes();
        }

        private static void CancelProbe(PortWatch watch)
        {
            watch.Timer.Stop();
            watch.Sequence++;
            watch.Cancellation?.Cancel();
            watch.Cancellation?.Dispose();
            watch.Cancellation = null;
        }

        private void RefreshPortProbe(ServerKind service, bool edited = false)
        {
            var watch = portWatches[(int)service];
            CancelProbe(watch);
            if (!ProbesActive) return;
            var box = PortBox(service);
            var candidate = Candidate(service, box.Value);
            if (rejected.ContainsKey(box) || !candidate.CanProbe) return;
            // Reflect an existing Overview conflict immediately. Do not clear a typed Busy state
            // on a service update; only a new observation (or an edit) can invalidate that result.
            if (candidate.IsSaved || edited)
                SetProbeState(service, candidate, default(PortProbeResult));
            ScheduleProbe(watch, candidate, edited: true, box.State);
        }

        private void ScheduleProbe(PortWatch watch, PortFieldCandidate candidate, bool edited, FieldState state)
        {
            int delay = PortFieldLogic.NextDelay(ProbesActive, candidate.CanProbe, edited, state);
            if (delay == 0) return;
            watch.Timer.Interval = delay;
            watch.Timer.Start();
        }

        private void SetProbeState(ServerKind service, PortFieldCandidate candidate, PortProbeResult probe)
        {
            var watch = portWatches[(int)service];
            var box = PortBox(service);
            var decision = candidate.Decide(watch.Status, probe, watch.ServicePort == candidate.Port ? watch.Conflict : null, text);
            box.State = decision.State;
            if (candidate.ShouldConfirmDraft(probe.State, decision.State, watch.AwaitingDraftVerdict))
                SetStatus(SettingsStatusKind.Valid, text.Get("ValidChange"), service);
            if (probe.State != PortProbeState.Pending) watch.AwaitingDraftVerdict = false;
            PublishPortConflict(service, decision.Message);
        }

        private void PublishPortConflict(ServerKind service, string message)
        {
            var watch = portWatches[(int)service];
            bool refresh = watch.ObservedConflict == message;
            watch.ObservedConflict = message;
            PortProbeMessageChanged?.Invoke(service, message, refresh);
        }

        private async void ProbeField(ServerKind service)
        {
            var watch = portWatches[(int)service];
            watch.Timer.Stop();
            if (!ProbesActive) return;
            var box = PortBox(service);
            string raw = box.Value;
            var candidate = Candidate(service, raw);
            if (!candidate.CanProbe || rejected.ContainsKey(box)) return;
            long sequence = watch.Sequence;
            watch.Cancellation = new CancellationTokenSource();
            var token = watch.Cancellation.Token;
            PortProbeResult result;
            string error = null;
            try
            {
                result = await Task.Run(() => probePort(service, candidate.Port), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception failure)
            {
                result = new PortProbeResult(PortProbeState.Unknown);
                error = failure.Message;
            }
            if (!ProbesActive || !PortFieldLogic.IsCurrent(sequence, raw, watch.Sequence, box.Value)) return;
            watch.Cancellation.Dispose();
            watch.Cancellation = null;
            if (error != null && !probeErrorLogged)
            {
                probeErrorLogged = true;
                probeLog?.Invoke("Warning: Settings port probe failed: " + error);
            }
            SetProbeState(service, candidate, result);
            ScheduleProbe(watch, candidate, edited: false, box.State);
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
            apacheConfirm.ApplyStyle(theme, scale, theme.Card);
            mariaDbConfirm.ApplyStyle(theme, scale, theme.Card);
            themeCombo.ApplyStyle(theme, scale, theme.Card);
            languageCombo.ApplyStyle(theme, scale, theme.Card);
            var switches = new[] { minimizedSwitch, minimizeToTraySwitch, closeToTraySwitch, browserSwitch, autoStartSwitch };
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
            int portHeight = DrawHelpers.Px(UiLayout.SettingsPortHeightLogical, scale);
            int confirmGap = DrawHelpers.Px(UiLayout.SettingsPortConfirmGapLogical, scale);
            int portMinFieldW = DrawHelpers.Px(54, scale);
            int portControlsW = portMinFieldW + portHeight + confirmGap;
            int comboMinW = Math.Max(DrawHelpers.Px(60, scale),
                Math.Max(themeCombo.MeasureMinWidth(scale), languageCombo.MeasureMinWidth(scale)));
            int leftMinW = cardPadX * 2 + Math.Max(portMaxLabelW + labelGap + portControlsW, lookMaxLabelW + labelGap + comboMinW);
            int rightMinW = cardPadX * 2;
            for (int i = 0; i < switches.Length; i++)
                rightMinW = Math.Max(rightMinW, cardPadX * 2 + switches[i].MeasureMinWidth(scale));

            UiLayout.SplitSettingsColumns(innerW, gap, leftMinW, rightMinW, out int leftW, out int rightW);
            int rightX = padX + leftW + gap;

            int headGap = DrawHelpers.Px(UiLayout.SettingsHeadingGapLogical, scale);
            int smallCardH = cardPadY + labH + headGap + ctlH + rowGap + ctlH + cardPadY;
            portsCardRect = new Rectangle(padX, padY, leftW, smallCardH + 2 * (portHeight - ctlH)
                + DrawHelpers.Px(UiLayout.SettingsPortBottomPadLogical, scale) - cardPadY);
            lookCardRect = new Rectangle(padX, portsCardRect.Bottom + gap, leftW, smallCardH);
            behavCardRect = new Rectangle(rightX, padY, rightW, UiLayout.ComputeBehaviorCardHeight(scale));

            int rootCardH = cardPadY + labH + headGap + ctlH + cardPadY;
            rootCardRect = new Rectangle(padX, Math.Max(lookCardRect.Bottom, behavCardRect.Bottom) + gap, innerW, rootCardH);

            // Ports controls (stacked).
            int leftInnerW = Math.Max(40, leftW - cardPadX * 2);
            int portLabelW = UiLayout.ComputeLabelColumnWidth(leftInnerW, portMaxLabelW, labelGap, portControlsW);
            int portFieldW = Math.Min(DrawHelpers.Px(86, scale), Math.Max(DrawHelpers.Px(44, scale), leftInnerW - portLabelW - portHeight - confirmGap));
            int p1Y = portsCardRect.Y + cardPadY + labH + headGap;
            apachePortBox.Bounds = new Rectangle(portsCardRect.X + cardPadX + portLabelW, p1Y, portFieldW, portHeight);
            mariaDbPortBox.Bounds = new Rectangle(portsCardRect.X + cardPadX + portLabelW, p1Y + portHeight + rowGap, portFieldW, portHeight);
            apacheConfirm.Bounds = new Rectangle(apachePortBox.Right + confirmGap, apachePortBox.Top, portHeight, portHeight);
            mariaDbConfirm.Bounds = new Rectangle(mariaDbPortBox.Right + confirmGap, mariaDbPortBox.Top, portHeight, portHeight);

            // Appearance selects.
            int lookLabelW = UiLayout.ComputeLabelColumnWidth(leftInnerW, lookMaxLabelW, labelGap, comboMinW);
            int comboX = lookCardRect.X + cardPadX + lookLabelW;
            int comboW = Math.Max(DrawHelpers.Px(54, scale), lookCardRect.Right - cardPadX - comboX);
            int l1Y = lookCardRect.Y + cardPadY + labH + headGap;
            themeCombo.Bounds = new Rectangle(comboX, l1Y, comboW, ctlH);
            languageCombo.Bounds = new Rectangle(comboX, l1Y + ctlH + rowGap, comboW, ctlH);

            // Five equal hit targets with a separate 4 logical px gap between rows.
            int swTop = behavCardRect.Y + DrawHelpers.Px(UiLayout.BehaviorPadLogical, scale) + labH +
                DrawHelpers.Px(UiLayout.BehaviorHeadingGapLogical, scale);
            int swH = DrawHelpers.Px(UiLayout.BehaviorSwitchHeightLogical, scale);
            for (int i = 0; i < switches.Length; i++)
                switches[i].Bounds = new Rectangle(behavCardRect.X + cardPadX, swTop + i * (swH + rowGap), behavCardRect.Width - cardPadX * 2, swH);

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

            UiOverflowCheck.Check(overflows, "Settings.Port.Digits", "65535", apachePortBox.Input.Font,
                apachePortBox.Input.Width, noPadding: true);
            if (apacheConfirm.Right > portsCardRect.Right - cardPadX || mariaDbConfirm.Right > portsCardRect.Right - cardPadX)
                overflows.Add("Settings port confirm buttons extend past the card padding");

            themeCombo.CollectTextOverflows(overflows, "Settings.Combo.Theme");
            languageCombo.CollectTextOverflows(overflows, "Settings.Combo.Language");
            browserSwitch.CollectTextOverflows(overflows, "Settings.Switch.OpenBrowser");
            minimizedSwitch.CollectTextOverflows(overflows, "Settings.Switch.StartMinimized");
            minimizeToTraySwitch.CollectTextOverflows(overflows, "Settings.Switch.MinimizeToTray");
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
            next.MinimizeToTray = minimizeToTraySwitch.Checked;
            next.CloseToTray = closeToTraySwitch.Checked;
            next.AutoStart = autoStartSwitch.Checked;
            if (SameSettings(committed, next)) return;
            RequestApply(next, field: null);
        }

        private void RequestApply(LauncherSettings next, FieldBox field, string fallbackRoot = null)
        {
            applyingField = field;
            committed = next.Clone();
            ApplyRequested?.Invoke(next, fallbackRoot);
        }

        private void OnPortTextChanged(bool isApache)
        {
            var box = isApache ? apachePortBox : mariaDbPortBox;
            if (IgnoreTextChange(box, (isApache ? committed.ApachePort : committed.MariaDbPort).ToString(CultureInfo.InvariantCulture))) return;
            var service = isApache ? ServerKind.Apache : ServerKind.MariaDb;
            var watch = portWatches[(int)service];
            CancelProbe(watch);
            watch.AwaitingDraftVerdict = false;
            PublishPortConflict(service, null);
            PortDraftStarted?.Invoke(service);
            UpdatePortConfirmButtons();
            int other = isApache ? committed.MariaDbPort : committed.ApachePort;
            string otherName = isApache ? "MariaDB" : "Apache";
            string error = ValidateSinglePort(box.Value, other, otherName, out int port);
            if (error != null)
            {
                HandleInvalid(box, leavingField: false, savedValue: null, error);
                return;
            }
            int current = isApache ? committed.ApachePort : committed.MariaDbPort;
            box.State = FieldState.Normal;
            watch.AwaitingDraftVerdict = port != current;
            if (port == current) PortFieldChanged?.Invoke(service);
            RefreshPortProbe(service, edited: true);
        }

        private string PortError(FieldBox box, bool isApache) => ValidateSinglePort(box.Value,
            isApache ? committed.MariaDbPort : committed.ApachePort, isApache ? "MariaDB" : "Apache", out _);

        private void ConfirmPort(ServerKind service)
        {
            var box = PortBox(service);
            bool isApache = service == ServerKind.Apache;
            if (IgnoreCommit(box, false, SavedPort(isApache))) return;
            var candidate = Candidate(service, box.Value);
            switch (candidate.ConfirmDraft())
            {
                case PortEditAction.Invalid:
                    HandleInvalid(box, leavingField: false, savedValue: null, PortError(box, isApache));
                    return;
                case PortEditAction.Confirm:
                    CancelProbe(portWatches[(int)service]);
                    PublishPortConflict(service, null);
                    PortDraftStarted?.Invoke(service);
                    SetFieldValue(box, candidate.Port.ToString(CultureInfo.InvariantCulture));
                    var next = committed.Clone();
                    if (isApache) next.ApachePort = candidate.Port;
                    else next.MariaDbPort = candidate.Port;
                    RequestApply(next, box);
                    return;
            }
        }

        private PortEditExit PortExit(Control previous, Control paired)
        {
            // ActiveControl is retained across app activation changes. LostFocus on
            // the native edit is not evidence that the draft was abandoned.
            var next = FindForm()?.ActiveControl;
            if (next == null || ReferenceEquals(next, previous)) return PortEditExit.WindowDeactivated;
            return ReferenceEquals(next, paired) ? PortEditExit.OwnControl : PortEditExit.OtherControl;
        }

        private void LeavePort(ServerKind service, PortEditExit exit)
        {
            bool isApache = service == ServerKind.Apache;
            var box = PortBox(service);
            string savedValue = SavedPort(isApache);
            var action = Candidate(service, box.Value).LeaveDraft(exit);
            if (exit == PortEditExit.WindowDeactivated || IgnoreCommit(box, true, savedValue)) return;
            switch (action)
            {
                case PortEditAction.RevertInvalid:
                    portWatches[(int)service].AwaitingDraftVerdict = false;
                    HandleInvalid(box, leavingField: true, savedValue, PortError(box, isApache));
                    UpdatePortConfirmButtons();
                    break;
                case PortEditAction.Revert:
                    portWatches[(int)service].AwaitingDraftVerdict = false;
                    PublishPortConflict(service, null);
                    PortDraftStarted?.Invoke(service);
                    SetFieldValue(box, savedValue);
                    box.State = FieldState.Normal;
                    RefreshPortProbe(service);
                    UpdatePortConfirmButtons();
                    break;
            }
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
                {
                    if (!ReferenceEquals(box, rootBox) || !RecoverSavedRoot())
                        RestoreRejectedField(box, savedValue);
                }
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
            if (box == apachePortBox) RefreshPortProbe(ServerKind.Apache);
            else if (box == mariaDbPortBox) RefreshPortProbe(ServerKind.MariaDb);
        }

        internal void RevertInvalidFields()
        {
            RevertPortDrafts();
            Revert(rootBox, saved.RootDirectory, () => CommitRoot(leavingField: true));

            void Revert(FieldBox box, string value, Action leave)
            {
                if (rejected.ContainsKey(box))
                {
                    if (!ReferenceEquals(box, rootBox) || !RecoverSavedRoot()) RestoreRejectedField(box, value);
                }
                else if (box.State == FieldState.Invalid) leave();
            }
        }

        internal void RevertPortDrafts()
        {
            LeavePort(ServerKind.Apache, PortEditExit.EditorDismissed);
            LeavePort(ServerKind.MariaDb, PortEditExit.EditorDismissed);
        }

        private string SavedPort(bool isApache) => (isApache ? saved.ApachePort : saved.MariaDbPort).ToString(CultureInfo.InvariantCulture);

        private void HandleInvalid(FieldBox box, bool leavingField, string savedValue, string error)
        {
            if (leavingField && ReferenceEquals(box, rootBox) && RecoverSavedRoot()) return;
            var edit = InvalidFieldEdit.Decide(leavingField, savedValue, error, savedText => text.Format("InvalidValueRestored", savedText));
            if (edit.RestoredValue == null) box.State = FieldState.Invalid;
            else
            {
                syncing = true;
                try { box.Value = edit.RestoredValue; box.State = FieldState.Normal; }
                finally { syncing = false; }
            }
            ServerKind? service = box == apachePortBox ? ServerKind.Apache : box == mariaDbPortBox ? ServerKind.MariaDb : (ServerKind?)null;
            SetStatus(edit.Kind, edit.Message, service);
            if (edit.RestoredValue != null)
            {
                if (box == apachePortBox) RefreshPortProbe(ServerKind.Apache);
                else if (box == mariaDbPortBox) RefreshPortProbe(ServerKind.MariaDb);
            }
        }

        // Called on entry to Settings and before reverting an invalid root edit, not by a watcher.
        internal bool RecoverSavedRoot()
        {
            if (syncing || inputBlocked) return false;
            var safe = WebRootValidator.ResolveSafeRevertRoot(folder, saved.RootDirectory, out var savedValidation);
            if (savedValidation.IsValid) return false;
            if (safe == null)
            {
                rootBox.State = FieldState.Invalid;
                SetStatus(SettingsStatusKind.Invalid, text.Get("NoSafeWebRoot"));
                return true;
            }
            ApplyRecoveredRoot(safe);
            return true;
        }

        private void ApplyRecoveredRoot(string safe)
        {
            var stored = Configuration.StoreRoot(folder, safe);
            ClearRejection(rootBox);
            SetFieldValue(rootBox, stored);
            rootBox.State = FieldState.Normal;
            var next = committed.Clone();
            next.RootDirectory = stored;
            RequestApply(next, rootBox, fallbackRoot: stored);
        }

        private void BrowseFolder()
        {
            if (inputBlocked) return;
            var initial = WebRootValidator.InitialBrowseFolder(folder, saved.RootDirectory);
            var selection = folderPicker.Pick(FindForm(), text.Get("DocumentRoot"), initial);
            if (selection == null)
            {
                RecoverSavedRoot();
                return;
            }

            // An unreadable selection is an empty path, so the existing validation restores the saved root.
            rootBox.Value = selection;
            CommitRoot(leavingField: true);
        }

        private string ValidateSinglePort(string raw, int otherPort, string otherName, out int port)
        {
            port = 0;
            var candidate = new PortFieldCandidate(raw, 0, otherPort);
            port = candidate.Port;
            if (!candidate.InRange) return text.Get("PortRangeShort");
            if (!candidate.CanProbe)
                return text.Format("PortDuplicate", otherName);
            return null;
        }

        private static bool SameSettings(LauncherSettings a, LauncherSettings b) =>
            a.ApachePort == b.ApachePort && a.MariaDbPort == b.MariaDbPort &&
            string.Equals(a.RootDirectory, b.RootDirectory, StringComparison.Ordinal) &&
            a.Language == b.Language && a.Theme == b.Theme &&
            a.OpenBrowser == b.OpenBrowser && a.StartMinimized == b.StartMinimized &&
            a.MinimizeToTray == b.MinimizeToTray && a.CloseToTray == b.CloseToTray && a.AutoStart == b.AutoStart;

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
            DrawCard(behavCardRect, text.Get("Behavior"), DrawHelpers.Px(UiLayout.BehaviorPadLogical, scale));
            DrawCard(rootCardRect, text.Get("WebRoot"));

            // Field labels inside Ports & Appearance cards.
            DrawRowLabel(portsCardRect.X + cardPadX, apachePortBox.Top, apachePortBox.Left - portsCardRect.X - cardPadX, apachePortBox.Height, "Apache");
            DrawRowLabel(portsCardRect.X + cardPadX, mariaDbPortBox.Top, mariaDbPortBox.Left - portsCardRect.X - cardPadX, mariaDbPortBox.Height, "MariaDB");
            DrawRowLabel(lookCardRect.X + cardPadX, themeCombo.Top, themeCombo.Left - lookCardRect.X - cardPadX, themeCombo.Height, text.Get("Theme"));
            DrawRowLabel(lookCardRect.X + cardPadX, languageCombo.Top, languageCombo.Left - lookCardRect.X - cardPadX, languageCombo.Height, text.Get("Language"));

            void DrawCard(Rectangle rect, string heading, int? headingPadY = null)
            {
                DrawHelpers.FillAndDrawRounded(g, rect, r, theme.Card, theme.Border, bw);
                TextRenderer.DrawText(g, heading, sectionFont,
                    new Rectangle(rect.X + cardPadX, rect.Y + (headingPadY ?? cardPadY), Math.Max(20, rect.Width - cardPadX * 2), labH),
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
            if (disposing && !IsDisposed)
            {
                StopPortProbes();
                foreach (var watch in portWatches) watch.Timer.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                rejectedHints.Dispose();
                confirmHints.Dispose();
                UiFonts.DisposeOwned(ref sectionFont);
                UiFonts.DisposeOwned(ref labelFont);
            }
        }
    }
}
