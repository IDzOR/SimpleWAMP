using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SimpleWamp.App.Ui;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal enum Page { General, Settings, Php, About }

    // V2 "Lišta" root client view: 52px vertical icon rail (with bottom service status icons) + 4 pages + bottom-right transient message + optional non-modal notice.
    // All positioning is explicit pixel math from ONE scale factor; zero AutoScaleMode or nested TableLayoutPanel guessing.
    internal sealed class LauncherView : Panel
    {
        internal const int LogicalWidth = UiLayout.BaseClientLogicalWidth;
        internal const int LogicalHeight = UiLayout.BaseClientLogicalHeight;
        internal const int TransientMessageLogicalHeight = UiLayout.TransientMessageLogicalHeight;
        internal const int NoticeBarLogicalHeight = UiLayout.NoticeBarLogicalHeight;
        internal const int RailLogicalWidth = UiLayout.RailLogicalWidth;

        private readonly TransientMessage transientMessage;
        private readonly NoticeBar noticeBar;
        private readonly NavRail navRail;
        private readonly OverviewPage overviewPage;
        private readonly SettingsPage settingsPage;
        private readonly AboutPage aboutPage;
        private readonly PhpPage phpPage;
        private readonly Dictionary<Page, Control> pages;
        private readonly ServerStatus[] serverStatuses = new ServerStatus[2];
        private readonly bool[] serverCanStop = new bool[2];
        private readonly string[] serverConflicts = new string[2];
        private readonly bool[] serverFailures = new bool[2];
        private readonly int[] serverPorts = new int[2];
        private string phpBranch;
        private bool controlsEnabled = true;
        private UiTheme theme;
        private double scale = 1.0;
        private Localizer text;

        internal Page CurrentPage { get; private set; } = Page.General;
        internal bool IsNoticeVisible => noticeBar.Visible;
        internal string NoticeMessage => noticeBar.Message;
        internal int RequiredLogicalHeight => UiLayout.ComputeRequiredClientLogicalHeight(IsNoticeVisible);
        internal Control LogsAnchor => overviewPage.LogsButton;
        internal event Action<LauncherSettings, string> SettingsApplyRequested;
        internal event Action<PhpAction, string> PhpActionRequested;
        internal event Action<Action<LauncherSettings>> SettingRequested;
        internal event Action NoticeDismissed;
        internal event Action<bool> NoticeVisibilityChanged;
        internal event Action<Page> PageChanged;

        internal LauncherView(string folder, LauncherSettings settings, Localizer text, UiTheme theme,
            Action<string> dispatch, double initialScale, IFolderPicker folderPicker,
            Func<ServerKind, int, PortProbeResult> probePort, Action<string> probeLog, bool preview = false)
        {
            this.text = text;
            this.theme = theme;
            scale = initialScale > 0 ? initialScale : 1.0;
            serverPorts[0] = settings.ApachePort;
            serverPorts[1] = settings.MariaDbPort;
            phpBranch = settings.PhpBranch;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;

            transientMessage = new TransientMessage { Name = "TransientMessage" };
            noticeBar = new NoticeBar { Name = "NoticeBar" };
            noticeBar.Dismissed += () => NoticeDismissed?.Invoke();
            navRail = new NavRail { Name = "NavRail" };
            navRail.PageSelected += ShowPage;

            overviewPage = new OverviewPage(dispatch, OpenConflictPort) { Name = "OverviewPage" };
            settingsPage = new SettingsPage(folder, settings, text, folderPicker, probePort, probeLog) { Name = "SettingsPage", Visible = false };
            settingsPage.ApplyRequested += (proposed, fallbackRoot) => SettingsApplyRequested?.Invoke(proposed, fallbackRoot);
            settingsPage.StatusChanged += SetSettingsStatus;
            settingsPage.PortDraftStarted += transientMessage.BeginPortDraft;
            settingsPage.EditCorrected += transientMessage.Corrected;
            settingsPage.PortFieldChanged += transientMessage.OnPortChangedOrReverted;
            settingsPage.PortProbeMessageChanged += (service, message, refresh) =>
            {
                if (CurrentPage == Page.Settings) transientMessage.UpdateLivePortConflict(service, message, refresh);
            };
            phpPage = new PhpPage(folder, settings, text, preview) { Name = "PhpPage", Visible = false };
            phpPage.ActionRequested += (action, branch) => PhpActionRequested?.Invoke(action, branch);
            phpPage.SettingRequested += change => SettingRequested?.Invoke(change);
            aboutPage = new AboutPage(folder, phpBranch, dispatch) { Name = "AboutPage", Visible = false };

            pages = new Dictionary<Page, Control>
            {
                { Page.General, overviewPage },
                { Page.Settings, settingsPage },
                { Page.Php, phpPage },
                { Page.About, aboutPage }
            };

            Controls.Add(transientMessage);
            Controls.Add(noticeBar);
            Controls.Add(navRail);
            Controls.Add(overviewPage);
            Controls.Add(settingsPage);
            Controls.Add(phpPage);
            Controls.Add(aboutPage);

            ApplyText(text);
            ShowPage(Page.General);
            ApplyLayout(theme, scale);
        }

        internal void ShowPage(Page page)
        {
            if (CurrentPage != page)
            {
                SettingsVisit++;
                bool leavingSettings = CurrentPage == Page.Settings;
                transientMessage.PageChanged(leavingSettings);
                if (leavingSettings) settingsPage.RevertInvalidFields();
            }
            CurrentPage = page;
            if (page == Page.Php || page == Page.General) RescanPhp();
            if (page == Page.About) aboutPage.RefreshVersions(phpBranch);
            foreach (var entry in pages) entry.Value.Visible = entry.Key == page;
            navRail.SetActivePage(page);
            if (theme != null) LayoutAll();
            PageChanged?.Invoke(page);
        }

        internal List<string> CollectTextOverflows(Page page)
        {
            var overflows = new List<string>();
            if (page == Page.General) overviewPage.CollectTextOverflows(overflows);
            else if (page == Page.Settings) settingsPage.CollectTextOverflows(overflows);
            else if (page == Page.Php) phpPage.CollectTextOverflows(overflows);
            else if (page == Page.About) aboutPage.CollectTextOverflows(overflows);
            return overflows;
        }

        private void OpenConflictPort(int serverIndex)
        {
            ShowPage(Page.Settings);
            settingsPage.FocusPort(serverIndex);
        }

        internal void ApplyText(Localizer localizer)
        {
            text = localizer;
            navRail.ApplyText(text);
            overviewPage.ApplyText(text);
            SyncServerCards();
            if (theme != null) LayoutAll();
        }

        internal void SyncSettings(LauncherSettings settings, Localizer localizer)
        {
            bool languageChanged = !ReferenceEquals(text, localizer);
            bool apachePortChanged = serverPorts[0] != settings.ApachePort;
            bool dbPortChanged = serverPorts[1] != settings.MariaDbPort;
            serverPorts[0] = settings.ApachePort;
            serverPorts[1] = settings.MariaDbPort;
            phpBranch = settings.PhpBranch;
            if (apachePortChanged) transientMessage.OnPortChangedOrReverted(ServerKind.Apache);
            if (dbPortChanged) transientMessage.OnPortChangedOrReverted(ServerKind.MariaDb);
            settingsPage.SyncFromSettings(settings, localizer);
            phpPage.Sync(settings, localizer);
            if (languageChanged) ApplyText(localizer);
            else SyncServerCards();
        }

        internal void ApplyTheme(UiTheme palette)
        {
            theme = palette;
            ApplyLayout(theme, scale);
        }

        internal void ApplyScale(double uiScale)
        {
            if (uiScale <= 0) return;
            scale = uiScale;
            ApplyLayout(theme, scale);
        }

        internal void ApplyLayout(UiTheme palette, double uiScale)
        {
            theme = palette;
            scale = uiScale;
            BackColor = theme.Page;
            LayoutAll();
        }

        internal void LayoutAll()
        {
            if (theme == null) return;
            int msgH = DrawHelpers.Px(TransientMessageLogicalHeight, scale);
            int railW = DrawHelpers.Px(RailLogicalWidth, scale);
            int w = Math.Max(railW + 100, Width);
            int h = Math.Max(msgH + 100, Height);
            int contentW = Math.Max(100, w - railW);

            int noticeH = noticeBar.DesiredHeight(scale);
            int bodyH = UiLayout.ComputePageViewportHeight(h, scale, noticeH > 0);

            navRail.Bounds = new Rectangle(0, 0, railW, h);
            navRail.ApplyLayout(theme, scale);

            if (noticeH > 0)
            {
                noticeBar.Bounds = new Rectangle(railW, h - noticeH, contentW, noticeH);
                noticeBar.ApplyLayout(theme, scale);
            }

            int bottomMargin = DrawHelpers.Px(UiLayout.TransientMessageBottomMarginLogical, scale);
            var msgRect = UiLayout.ComputeTransientMessageBounds(railW, contentW, h, noticeH, msgH, bottomMargin);
            transientMessage.Bounds = new Rectangle(msgRect.X, msgRect.Y, msgRect.Width, msgRect.Height);
            transientMessage.ApplyStyle(theme, scale);

            var pageBounds = new Rectangle(railW, 0, contentW, bodyH);
            overviewPage.Bounds = pageBounds;
            settingsPage.Bounds = pageBounds;
            phpPage.Bounds = pageBounds;
            aboutPage.Bounds = pageBounds;

            overviewPage.ApplyLayout(theme, scale, text);
            settingsPage.ApplyLayout(theme, scale, text);
            phpPage.ApplyLayout(theme, scale, text);
            aboutPage.ApplyLayout(theme, scale, text);
            Invalidate(true);
        }

        internal void SetServer(int index, ServerStatus status, bool canStop, bool enabled, int port, string conflictMessage, bool failed = false)
        {
            bool hadConflict = !string.IsNullOrEmpty(serverConflicts[index]);
            bool hasConflict = !string.IsNullOrEmpty(conflictMessage);
            bool conflictChanged = (serverConflicts[index] != conflictMessage);
            if (serverStatuses[index] != status) RescanPhp();
            if (CurrentPage == Page.About && serverStatuses[index] != status) aboutPage.RefreshVersions(phpBranch);
            serverStatuses[index] = status;
            serverCanStop[index] = canStop;
            controlsEnabled = enabled;
            serverPorts[index] = port;
            serverConflicts[index] = conflictMessage;
            serverFailures[index] = failed;
            transientMessage.OnServiceStateUpdated(index == 0 ? ServerKind.Apache : ServerKind.MariaDb, status, hadConflict, hasConflict);
            settingsPage.SetPortServiceState(index == 0 ? ServerKind.Apache : ServerKind.MariaDb, status, port, conflictMessage);
            SyncServerCards();
            if (conflictChanged && theme != null) overviewPage.LayoutChildren();
        }

        private void SyncServerCards()
        {
            overviewPage.ApacheCard.Extra = phpPage.ActiveVersion == null ? null : "PHP " + phpPage.ActiveVersion;
            overviewPage.ApacheCard.UpdateState(serverStatuses[0], serverCanStop[0], controlsEnabled, serverPorts[0], serverConflicts[0], text);
            overviewPage.MariaDbCard.UpdateState(serverStatuses[1], serverCanStop[1], controlsEnabled, serverPorts[1], serverConflicts[1], text);
            bool anyConflict = overviewPage.ApacheCard.HasConflict || overviewPage.MariaDbCard.HasConflict;
            navRail.SetConflictBadge(anyConflict);
            SyncRailStatusIcons();
        }

        private void SyncRailStatusIcons()
        {
            for (int i = 0; i < 2; i++)
            {
                string name = i == 0 ? "Apache" : "MariaDB";
                bool hasConflict = !string.IsNullOrEmpty(serverConflicts[i]);
                var state = RailStatus.Map(serverStatuses[i], hasConflict, serverFailures[i]);
                string accessible = RailStatus.FormatAccessibleName(name, serverStatuses[i], hasConflict, serverFailures[i], text);
                navRail.SetServiceStatus(i, state, accessible);
            }
        }

        internal int SettingsVisit { get; private set; }
        private bool IsSettingsVisit(int visit) => (CurrentPage == Page.Settings || CurrentPage == Page.Php) && SettingsVisit == visit;

        internal void RevertPortDrafts() => settingsPage.RevertPortDrafts();

        internal void RecoverSavedRoot() => settingsPage.RecoverSavedRoot();
        internal void SetSettingsInputBlocked(bool blocked)
        {
            settingsPage.SetInputBlocked(blocked);
            phpPage.SetBlocked(blocked);
        }

        internal PhpPageModel Php => phpPage.Model;
        internal void RefreshPhpState() => phpPage.RefreshState();
        internal void RescanPhp()
        {
            phpPage.Rescan(phpBranch);
            SyncServerCards();
        }

        internal void ShowClosing(string message)
        {
            settingsPage.StopPortProbes();
            transientMessage.BeginClosing(message);
        }

        internal void SetGlobalStatus(SettingsStatusKind kind, string message) =>
            transientMessage.SetMessage(kind, message);

        internal void SetPortConflictStatus(ServerKind service, string message) =>
            transientMessage.SetPortConflict(service, message);

        internal void SetApplyStatus(SettingsStatusKind kind, string message, int visit) =>
            transientMessage.SetApplyMessage(kind, message, IsSettingsVisit(visit));

        internal void ShowApplyFailure(LauncherSettings saved, Localizer localizer, string message, int visit, bool committed, ServerKind? conflictService = null)
        {
            bool sameVisit = IsSettingsVisit(visit);
            bool retained = settingsPage.SyncAfterApplyFailure(saved, localizer, sameVisit, committed, message);
            transientMessage.SetApplyMessage(retained ? SettingsStatusKind.Invalid : SettingsStatusKind.Error, message, sameVisit, conflictService);
        }

        private void SetSettingsStatus(SettingsStatusKind kind, string message, ServerKind? draftService)
        {
            if (CurrentPage == Page.Settings) transientMessage.SetMessage(kind, message, draftService);
        }

        internal void ShowNotice(string message)
        {
            bool wasVisible = noticeBar.Visible;
            noticeBar.ShowMessage(message, text);
            if (wasVisible != noticeBar.Visible) NoticeVisibilityChanged?.Invoke(noticeBar.Visible);
            if (theme != null) LayoutAll();
        }

        internal void HideNotice()
        {
            bool wasVisible = noticeBar.Visible;
            noticeBar.ShowMessage(null, text);
            if (wasVisible != noticeBar.Visible) NoticeVisibilityChanged?.Invoke(noticeBar.Visible);
            if (theme != null) LayoutAll();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) LayoutAll();
        }
    }
}
