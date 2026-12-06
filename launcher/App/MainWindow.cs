using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using SimpleWamp.App.Ui;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class MainWindow : Form
    {
        private readonly string folder, phpFolder, phpWarning;
        private LauncherSettings settings;
        private Localizer text;
        private readonly LauncherLog log;
        private readonly ServerController apache, db;
        private readonly EventWaitHandle activation, testExit;
        private readonly IReadOnlyList<string> startupWarnings;
        private readonly double previewScale;
        private readonly int? testDpiOverride;
        private readonly Icon appIcon;
        private readonly Dictionary<TrayState, Icon> trayIcons;
        private readonly NotifyIcon tray;
        private readonly CancellationTokenSource closingToken = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 750 };
        private LauncherView view;
        private UiTheme theme;
        private ContextMenuStrip trayMenu, logs;
        private RegisteredWaitHandle activationWait, testExitWait;
        private Task pending = Task.CompletedTask;
        private LauncherSettings queuedSettings;
        private readonly string[] serverConflicts = new string[2];
        private readonly string[] serverFailures = new string[2];
        private readonly HashSet<string> loggedOverflows = new HashSet<string>(StringComparer.Ordinal);
        private int conflictTick;
        private double currentScale = 1.0;
        private bool closing, forceExit, canClose, resourcesDisposed;
        private TrayState? lastTrayState;
        private string lastTrayTooltip;
        internal int ExitCode { get; private set; }

        internal MainWindow(string folder, LauncherSettings settings, Localizer text, LauncherLog log,
            ServerController apache, ServerController db, EventWaitHandle activation,
            IReadOnlyList<string> startupWarnings, EventWaitHandle testExit = null, double previewScale = 0,
            string phpFolder = null, string phpWarning = null)
        {
            this.folder = folder;
            this.phpFolder = phpFolder;
            this.phpWarning = phpWarning;
            this.settings = settings;
            this.text = text;
            this.log = log;
            this.apache = apache;
            this.db = db;
            this.activation = activation;
            this.testExit = testExit;
            this.startupWarnings = startupWarnings;
            this.previewScale = previewScale;
            testDpiOverride = Preview ? null : UiScale.ParseTestDpi(Environment.GetEnvironmentVariable(UiScale.TestDpiEnvironmentVariable));
            currentScale = UiScale.Resolve(96, testDpiOverride, previewScale);
            appIcon = TrayMenu.ReadAppIcon();
            if (!Preview)
            {
                trayIcons = new Dictionary<TrayState, Icon>
                {
                    { TrayState.Running, TrayMenu.ReadIcon(TrayState.Running) },
                    { TrayState.Partial, TrayMenu.ReadIcon(TrayState.Partial) },
                    { TrayState.Error, TrayMenu.ReadIcon(TrayState.Error) },
                    { TrayState.Idle, TrayMenu.ReadIcon(TrayState.Idle) },
                    { TrayState.Transition, TrayMenu.ReadIcon(TrayState.Transition) }
                };
                tray = new NotifyIcon();
                tray.DoubleClick += (_, __) => ShowWindow();
            }

            SuspendLayout();
            Icon = appIcon;
            Text = "SimpleWAMP";
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = Preview ? FormStartPosition.Manual : FormStartPosition.CenterScreen;
            if (Preview)
            {
                Location = new Point(-16000, -16000);
                ShowInTaskbar = false;
            }
            ClientSize = new Size(Px(LauncherView.LogicalWidth), Px(LauncherView.LogicalHeight));
            BuildView(Page.General);
            ResumeLayout(true);
            if (!Preview)
            {
                timer.Tick += (_, __) => RefreshStatus(sample: true);
                FormClosing += StopBeforeClose;
                RefreshStatus();
            }
        }

        private bool Preview => previewScale != 0;
        private int Px(int units) => UiScale.Pixels(units, currentScale);
        protected override bool ShowWithoutActivation => Preview;

        internal void Run()
        {
            using (var context = new ApplicationContext())
            {
                Application.Idle += Start;
                try { Application.Run(context); }
                finally { Application.Idle -= Start; }

                void Start(object sender, EventArgs e)
                {
                    Application.Idle -= Start;
                    context.MainForm = this;
                    if (!settings.StartMinimized) Show();
                    else
                    {
                        if (!IsHandleCreated) CreateHandle();
                        LogWindowState("Started minimized to the tray");
                    }
                    StartWindow();
                }
            }
        }

        internal void RenderPages(string directory, int percent)
        {
            TrayMenu.Verify(trayMenu, text);
            Show(); // Off-screen: WinForms creates native child handles; no service or tray is started.
            var size = new Size(Px(LauncherView.LogicalWidth), Px(LauncherView.LogicalHeight));
            ClientSize = size;
            view.Bounds = new Rectangle(Point.Empty, size);
            view.ApplyLayout(theme, currentScale);
            view.SetServer(0, ServerStatus.Running, true, true, settings.ApachePort, null);
            view.SetServer(1, ServerStatus.Stopped, false, true, settings.MariaDbPort, null);
            view.SetServerSummary(TrayState.Partial, null);
            foreach (Page page in Enum.GetValues(typeof(Page)))
            {
                view.ShowPage(page);
                view.LayoutAll();
                var overflows = view.CollectTextOverflows(page);
                if (overflows.Count > 0)
                {
                    foreach (var line in overflows)
                    {
                        log?.Write(line);
                        Console.Error.WriteLine(line);
                    }
                    throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                        "Text overflow on {0} ({1}-{2}-{3}): {4}", page, settings.Theme, percent, settings.Language, string.Join("; ", overflows)));
                }
                using (var bitmap = new Bitmap(size.Width, size.Height))
                {
                    view.DrawToBitmap(bitmap, new Rectangle(Point.Empty, size));
                    if (bitmap.GetPixel(Px(4), Px(8)).ToArgb() != theme.Bar.ToArgb() ||
                        bitmap.GetPixel(Px(LauncherView.RailLogicalWidth + 6), Px(4)).ToArgb() != theme.Page.ToArgb() ||
                        bitmap.GetPixel(size.Width - Px(4), size.Height - Px(4)).ToArgb() != theme.Bar.ToArgb())
                        throw new InvalidDataException("Screenshot does not contain the expected V2 rail and page background.");
                    bitmap.Save(Path.Combine(directory, $"{page.ToString().ToLowerInvariant()}-{settings.Theme}-{percent}-{settings.Language}.png"),
                        System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            Hide();
        }

        private void BuildView(Page page)
        {
            SuspendLayout();
            if (view != null) { Controls.Remove(view); view.Dispose(); }
            theme = UiTheme.FromSetting(settings.Theme);
            BackColor = theme.Page;
            view = new LauncherView(folder, settings, text, theme, Dispatch, currentScale);
            view.SettingsApplyRequested += RequestApplySettings;
            view.NoticeDismissed += () => view.HideNotice();
            view.NoticeVisibilityChanged += OnNoticeVisibilityChanged;
            view.PageChanged += _ => CheckAndLogTextOverflows();
            Controls.Add(view);
            view.ShowPage(page);
            if (IsHandleCreated) theme.ApplyTitleBar(Handle);
            RebuildMenus();
            lastTrayState = null;
            lastTrayTooltip = null;
            ResumeLayout(true);
        }

        private void RebuildMenus()
        {
            var previousTray = trayMenu;
            trayMenu = TrayMenu.Create(text, theme, Dispatch);
            if (tray != null) tray.ContextMenuStrip = trayMenu;
            previousTray?.Dispose();
            logs?.Dispose();
            logs = new ContextMenuStrip();
            AddLog("ApacheError", LogFiles.ApacheError);
            AddLog("ApacheAccess", LogFiles.ApacheAccess);
            AddLog("PhpError", LogFiles.PhpError);
            AddLog("MariaDbError", LogFiles.MariaDbError);
            AddLog("ApacheConsole", LogFiles.ApacheConsole);
            AddLog("MariaDbConsole", LogFiles.MariaDbConsole);
            AddLog("LauncherLog", LogFiles.Launcher);
            theme.ApplyMenu(logs);

            void AddLog(string key, string path) => logs.Items.Add(text.Get(key), null, (_, __) => SafeUi(() => OpenLog(path)));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            theme?.ApplyTitleBar(Handle);
            if (!Preview) ApplyWindowScale(QueryWindowDpi(Handle), suggestedRect: null);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!Preview)
            {
                ApplyWindowScale(QueryWindowDpi(Handle), suggestedRect: null);
                log?.Write(string.Format(CultureInfo.InvariantCulture,
                    "First render scale: {0:0.00} (windowDpi={1}, testOverride={2}, client={3}x{4})",
                    currentScale, QueryWindowDpi(Handle), testDpiOverride?.ToString(CultureInfo.InvariantCulture) ?? "none",
                    ClientSize.Width, ClientSize.Height));
            }
            // Deterministic synchronous layout and paint on first Shown so no row can remain blank.
            view.Bounds = new Rectangle(Point.Empty, ClientSize);
            view.LayoutAll();
            Invalidate(true);
            Update();
            CheckAndLogTextOverflows();
        }

        private void CheckAndLogTextOverflows()
        {
            if (Preview || view == null || log == null || !IsHandleCreated || !Visible || ClientSize.Width < Px(200) || (!testDpiOverride.HasValue && testExit == null)) return;
            foreach (var line in view.CollectTextOverflows(view.CurrentPage))
            {
                if (loggedOverflows.Add(line)) log.Write(line);
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_SETTINGCHANGE = 0x001A;
            const int WM_DPICHANGED = 0x02E0;
            if (m.Msg == WM_DPICHANGED && !Preview && !testDpiOverride.HasValue && IsHandleCreated)
            {
                int oldDpi = (int)Math.Round(currentScale * 96.0);
                int newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                NativeRect? suggested = null;
                if (m.LParam != IntPtr.Zero)
                    suggested = Marshal.PtrToStructure<NativeRect>(m.LParam);
                ApplyWindowScale(newDpi, suggested);
                log?.Write(string.Format(CultureInfo.InvariantCulture,
                    "DPI changed: {0}->{1}, client={2}x{3}", oldDpi, newDpi, ClientSize.Width, ClientSize.Height));
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == WM_SETTINGCHANGE && m.LParam != IntPtr.Zero &&
                string.Equals(Marshal.PtrToStringUni(m.LParam), "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                QueueSystemThemeRefresh();
        }

        private void ApplyWindowScale(int windowDpi, NativeRect? suggestedRect)
        {
            double nextScale = UiScale.Resolve(windowDpi, testDpiOverride, previewScale);
            bool changed = Math.Abs(nextScale - currentScale) > 0.001;
            currentScale = nextScale;

            int effectiveFrameDpi = windowDpi > 0 ? windowDpi : 96;
            MeasureFrameForDpi(effectiveFrameDpi, out int frameW, out int frameH);
            int logicalH = view != null ? view.RequiredLogicalHeight : LauncherView.LogicalHeight;
            UiScale.ComputeWindowSizeForDpi(LauncherView.LogicalWidth, logicalH,
                effectiveFrameDpi, testDpiOverride, previewScale, frameW, frameH,
                out int targetClientW, out int targetClientH, out int targetMinW, out int targetMinH);

            var targetClient = new Size(targetClientW, targetClientH);
            var targetMin = new Size(targetMinW, targetMinH);

            // Clear MinimumSize before resizing so 150% -> 100% moves are not blocked by the old larger minimum.
            if (MinimumSize != Size.Empty && MinimumSize != targetMin) MinimumSize = Size.Empty;
            if (suggestedRect.HasValue)
            {
                var s = suggestedRect.Value;
                UiScale.ComputeDpiChangedBounds(s.Left, s.Top, s.Right - s.Left, s.Bottom - s.Top,
                    targetMinW, targetMinH, out int x, out int y, out int w, out int h);
                SetWindowPos(Handle, IntPtr.Zero, x, y, w, h, 0x0014); // SWP_NOZORDER | SWP_NOACTIVATE
                if (UiScale.NeedsClientCorrection(ClientSize.Width, ClientSize.Height, targetClientW, targetClientH, 1,
                    out int corrW, out int corrH))
                {
                    ClientSize = new Size(corrW, corrH);
                }
            }
            else if (changed || ClientSize.Width < targetClient.Width || ClientSize.Height < targetClient.Height || !Visible)
            {
                if (ClientSize != targetClient) ClientSize = targetClient;
            }
            if (MinimumSize != targetMin) MinimumSize = targetMin;
            if (view != null)
            {
                view.Bounds = new Rectangle(Point.Empty, ClientSize);
                view.ApplyLayout(theme, currentScale);
                CheckAndLogTextOverflows();
            }
        }

        private void OnNoticeVisibilityChanged(bool visible)
        {
            if (Preview || !IsHandleCreated) return;
            int dpi = QueryWindowDpi(Handle);
            MeasureFrameForDpi(dpi, out int frameW, out int frameH);
            int logicalH = view != null ? view.RequiredLogicalHeight : LauncherView.LogicalHeight;
            UiScale.ComputeWindowSizeForDpi(LauncherView.LogicalWidth, logicalH,
                dpi, testDpiOverride, previewScale, frameW, frameH,
                out int targetClientW, out int targetClientH, out int targetMinW, out int targetMinH);
            var targetMin = new Size(targetMinW, targetMinH);
            if (MinimumSize != Size.Empty && MinimumSize != targetMin) MinimumSize = Size.Empty;
            int noticeDelta = Px(LauncherView.NoticeBarLogicalHeight);
            int desiredH = visible
                ? Math.Max(targetClientH, ClientSize.Height + noticeDelta)
                : Math.Max(targetClientH, ClientSize.Height - noticeDelta);
            int desiredW = Math.Max(targetClientW, ClientSize.Width);
            if (ClientSize.Width != desiredW || ClientSize.Height != desiredH)
                ClientSize = new Size(desiredW, desiredH);
            if (MinimumSize != targetMin) MinimumSize = targetMin;
            if (view != null)
            {
                view.Bounds = new Rectangle(Point.Empty, ClientSize);
                view.LayoutAll();
                CheckAndLogTextOverflows();
            }
        }

        private void MeasureFrameForDpi(int dpi, out int frameW, out int frameH)
        {
            var rect = new NativeRect();
            var cp = CreateParams;
            uint style = unchecked((uint)cp.Style);
            uint exStyle = unchecked((uint)cp.ExStyle);
            bool ok = false;
            try
            {
                ok = AdjustWindowRectExForDpi(ref rect, style, false, exStyle, (uint)Math.Max(96, dpi));
            }
            catch (EntryPointNotFoundException)
            {
                ok = AdjustWindowRectEx(ref rect, style, false, exStyle);
            }
            if (ok)
            {
                frameW = Math.Max(0, rect.Right - rect.Left);
                frameH = Math.Max(0, rect.Bottom - rect.Top);
            }
            else
            {
                frameW = Math.Max(0, Width - ClientSize.Width);
                frameH = Math.Max(0, Height - ClientSize.Height);
            }
        }

        private int QueryWindowDpi(IntPtr hwnd)
        {
            try
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi >= 96 && dpi <= 480) return (int)dpi;
            }
            catch (EntryPointNotFoundException) { /* Pre-1607 fallback. */ }
            return DeviceDpi > 0 ? DeviceDpi : 96;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AdjustWindowRectExForDpi(ref NativeRect lpRect, uint dwStyle, bool bMenu, uint dwExStyle, uint dpi);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AdjustWindowRectEx(ref NativeRect lpRect, uint dwStyle, bool bMenu, uint dwExStyle);

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => QueueSystemThemeRefresh();

        private void QueueSystemThemeRefresh()
        {
            if (!IsHandleCreated || IsDisposed) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (!closing && !IsDisposed && settings.Theme == "system") ApplyCurrentTheme();
                }));
            }
            catch (InvalidOperationException) { /* Handle destroyed while posting. */ }
        }

        private void ApplyCurrentTheme()
        {
            var updated = UiTheme.FromSetting(settings.Theme);
            if (theme.Dark == updated.Dark) return;
            theme = updated;
            BackColor = theme.Page;
            view.ApplyTheme(theme);
            if (IsHandleCreated) theme.ApplyTitleBar(Handle);
            theme.ApplyMenu(trayMenu);
            theme.ApplyMenu(logs);
            log?.Write("Theme applied: " + (theme.Dark ? "dark" : "light"));
        }

        private void StartWindow()
        {
            var ui = SynchronizationContext.Current;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            ApplyCurrentTheme();
            activationWait = Watch(ui, activation, () =>
            {
                log.Write("Activation UI callback entered");
                try { ShowWindow(); }
                finally { LogWindowState("Activation post-state"); }
            }, traceActivation: true);
            if (testExit != null) testExitWait = Watch(ui, testExit, Exit);
            tray.Visible = true;
            timer.Start();
            // R-3 / F-05: advisory startup & PHP-path warnings are non-modal so Exit/logoff is never blocked.
            var notices = new List<string>(startupWarnings);
            if (phpWarning != null) notices.Add(phpWarning);
            if (notices.Count > 0)
            {
                var combined = string.Join("  •  ", notices);
                view.ShowNotice(combined);
                if (!Visible)
                    tray.ShowBalloonTip(6000, Text, combined.Substring(0, Math.Min(combined.Length, 250)), ToolTipIcon.Warning);
            }
            BeginOperation(async () =>
            {
                if (settings.AutoStart) await StartBothAsync();
                if (!closing && settings.OpenBrowser && (!settings.AutoStart || apache.Status() == ServerStatus.Running))
                    OpenWithShell(Localhost);
            });
        }

        private RegisteredWaitHandle Watch(SynchronizationContext ui, EventWaitHandle signal, Action callback,
            bool traceActivation = false) => ThreadPool.RegisterWaitForSingleObject(signal, (_, __) =>
            {
                if (traceActivation) log.Write("Activation signal received");
                try { ui.Post(_ => { if (!IsDisposed) callback(); }, null); }
                catch (InvalidOperationException e)
                {
                    if (traceActivation) log.Write("Activation UI dispatch failed: " + e.Message);
                }
            }, null, Timeout.Infinite, false);

        private void LogWindowState(string label)
        {
            var created = IsHandleCreated;
            var hwnd = created ? Handle : IntPtr.Zero;
            log.Write($"{label}: Visible={Visible}; WindowState={WindowState}; ShowInTaskbar={ShowInTaskbar}; " +
                $"Handle created={created}; HWND=0x{hwnd.ToInt64():X}; NativeVisible={IsWindowVisible(hwnd)}; Iconic={IsIconic(hwnd)}");
        }

        private void ShowWindow()
        {
            if (closing) return;
            Show();
            var hwnd = Handle;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (IsIconic(hwnd)) NativeShowWindow(hwnd, 9); // SW_RESTORE
            else if (!IsWindowVisible(hwnd)) NativeShowWindow(hwnd, 5); // SW_SHOW
            Activate();
        }

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll", EntryPoint = "ShowWindow")]
        private static extern bool NativeShowWindow(IntPtr hwnd, int command);

        private string Localhost => "http://localhost:" + settings.ApachePort.ToString(CultureInfo.InvariantCulture) + "/";

        private void Dispatch(string command)
        {
            if (Preview || closing) return;
            SafeUi(() =>
            {
                switch (command)
                {
                    case "ToggleApache": BeginOperation(() => ToggleAsync(apache)); break;
                    case "RestartApache": BeginOperation(() => apache.RestartApacheAsync(closingToken.Token)); break;
                    case "ToggleDb": BeginOperation(() => ToggleAsync(db)); break;
                    case "StartAll": BeginOperation(StartBothAsync); break;
                    case "StopAll": BeginOperation(() => Both(() => StopCheckedAsync(apache), () => StopCheckedAsync(db))); break;
                    case "OpenLocalhost": OpenWithShell(Localhost); break;
                    case "PhpMyAdmin": OpenWithShell(Localhost + "phpmyadmin/"); break;
                    case "OpenRoot": OpenWithShell(Configuration.ResolveRoot(folder, settings.RootDirectory)); break;
                    case "GitHub": OpenWithShell("https://github.com/IDzOR/SimpleWAMP"); break;
                    case "Logs":
                        var anchor = view.LogsAnchor;
                        logs.Show(anchor, new Point(0, anchor.Height));
                        break;
                    case "Show": ShowWindow(); break;
                    case "Exit": Exit(); break;
                }
            });
        }

        private Task ToggleAsync(ServerController server) => server.HasProcesses ? StopCheckedAsync(server) : Start(server);
        private async Task Start(ServerController server, bool propagateConflict = false)
        {
            int idx = ReferenceEquals(server, apache) ? 0 : 1;
            serverFailures[idx] = null;
            try
            {
                await server.StartAsync(closingToken.Token);
            }
            catch (PortConflictException conflict)
            {
                // D-R3-10: show the port conflict inline in the affected server card (not a blocking dialog).
                log.Write("Warning: " + conflict.Message);
                serverConflicts[idx] = conflict.ShortMessage;
                if (!closing) RefreshStatus();
                if (propagateConflict) throw;
            }
            catch (OperationCanceledException) when (closing) { throw; }
            catch (Exception failure)
            {
                serverFailures[idx] = Describe(failure);
                if (!closing) RefreshStatus();
                throw;
            }
        }
        private Task StartBothAsync() => Both(() => Start(apache), () => Start(db));

        private async Task StopCheckedAsync(ServerController server)
        {
            int idx = ReferenceEquals(server, apache) ? 0 : 1;
            serverFailures[idx] = null;
            if (!await server.StopAsync()) throw new InvalidOperationException(text.Format("StopFailed", server.Name));
        }

        private async Task Both(Func<Task> one, Func<Task> two)
        {
            var errors = await Task.WhenAll(Attempt(one), Attempt(two));
            var messages = errors.Where(message => message != null).ToArray();
            if (messages.Length != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, messages));

            async Task<string> Attempt(Func<Task> action)
            {
                try { await action(); return null; }
                catch (OperationCanceledException) when (closing) { return null; }
                catch (Exception e) { return Describe(e); }
            }
        }

        private void RequestApplySettings(LauncherSettings choice)
        {
            if (Preview || closing) return;
            if (!pending.IsCompleted)
            {
                queuedSettings = choice;
                return;
            }
            BeginOperation(() => ApplySettingsLoopAsync(choice));
        }

        private async Task ApplySettingsLoopAsync(LauncherSettings first)
        {
            var next = first;
            while (next != null && !closing)
            {
                queuedSettings = null;
                await ApplyOneSettingChangeAsync(next);
                next = queuedSettings;
            }
        }

        private async Task ApplyOneSettingChangeAsync(LauncherSettings choice)
        {
            var runtime = new WindowSettingsRuntime(this);
            try
            {
                var result = await SettingsApplier.TryApplyAsync(folder, settings, choice, runtime, closingToken.Token);
                if (closing) return;
                if (result.Succeeded)
                {
                    log.Write("Settings applied");
                    view.SetSettingsStatus(SettingsStatusKind.Applied, text.Get("Applied"));
                    foreach (string name in result.Outcome.AnsiFallbacks)
                    {
                        var message = text.Format("AnsiTemplate", name);
                        log.Write("Warning: " + message);
                        view.ShowNotice(message);
                    }
                }
                else
                {
                    string statusMessage = FormatSettingsFailure(result.Failure);
                    log.Write("Settings apply failed: " + Describe(result.Failure));
                    view.SyncSettings(settings, text);
                    view.SetSettingsStatus(SettingsStatusKind.Error, statusMessage);
                    RefreshStatus();
                }
            }
            catch (OperationCanceledException) when (closing) { }
        }

        private string FormatSettingsFailure(Exception failure)
        {
            if (failure is WebRootValidationException rootEx)
                return WebRootValidator.FormatError(rootEx.Result, text);
            if (failure is PortConflictException conflict)
                return conflict.ShortMessage;
            if (failure is AggregateException agg)
            {
                var parts = new List<string>();
                foreach (var inner in agg.Flatten().InnerExceptions)
                    parts.Add(FormatSettingsFailure(inner));
                return string.Join("; ", parts);
            }
            return Describe(failure);
        }

        private sealed class WindowSettingsRuntime : ISettingsRuntime
        {
            private readonly MainWindow owner;
            internal WindowSettingsRuntime(MainWindow owner) => this.owner = owner;
            public bool ApacheHasProcesses => owner.apache.HasProcesses;
            public bool MariaDbHasProcesses => owner.db.HasProcesses;
            public bool ApacheCanReload => owner.apache.Status() == ServerStatus.Running;
            public Task StopApacheAsync(CancellationToken cancel) => owner.StopCheckedAsync(owner.apache);
            public Task StartApacheAsync(CancellationToken cancel) => owner.Start(owner.apache, propagateConflict: true);
            public Task ReloadApacheAsync(CancellationToken cancel) => owner.apache.RestartApacheAsync(cancel);
            public Task StopMariaDbAsync(CancellationToken cancel) => owner.StopCheckedAsync(owner.db);
            public Task StartMariaDbAsync(CancellationToken cancel) => owner.Start(owner.db, propagateConflict: true);

            public void SaveConfiguration(LauncherSettings choice, Action<string> ansiFallback) =>
                Configuration.Save(owner.folder, choice, System.Text.Encoding.Default, ansiFallback, owner.phpFolder);

            public void CommitLiveSettings(LauncherSettings choice, bool languageChanged)
            {
                owner.settings = choice;
                if (languageChanged) owner.text = Localizer.Load(owner.folder, owner.settings.Language);
                owner.apache.Reconfigure(owner.settings.ApachePort, owner.text);
                owner.db.Reconfigure(owner.settings.MariaDbPort, owner.text);
                if (languageChanged) owner.RebuildMenus();
                owner.view.SyncSettings(owner.settings, owner.text);
                owner.ApplyCurrentTheme();
                owner.RefreshStatus();
            }

            public void OnRestarting(SettingsRestartNotice notice)
            {
                string message = notice == SettingsRestartNotice.Both ? owner.text.Get("RestartingBoth")
                    : notice == SettingsRestartNotice.Apache ? owner.text.Format("RestartingService", "Apache")
                    : notice == SettingsRestartNotice.MariaDb ? owner.text.Format("RestartingService", "MariaDB")
                    : string.Empty;
                if (message.Length > 0)
                {
                    owner.view.SetSettingsStatus(SettingsStatusKind.Busy, message);
                    owner.view.Update();
                    owner.log?.Write("Settings restarting: " + message);
                }
            }
        }

        private async void BeginOperation(Func<Task> action)
        {
            if (closing || !pending.IsCompleted) return;
            pending = RunSafely(action);
            RefreshStatus();
            await pending;
            if (!closing)
            {
                RefreshStatus();
                if (queuedSettings != null)
                {
                    var next = queuedSettings;
                    queuedSettings = null;
                    BeginOperation(() => ApplySettingsLoopAsync(next));
                }
            }
        }

        private async Task RunSafely(Func<Task> action)
        {
            await Task.Yield();
            try
            {
                var running = action();
                if (!running.IsCompleted && !closing) RefreshStatus();
                await running;
            }
            catch (OperationCanceledException) when (closing) { }
            catch (Exception e) { Report(Describe(e)); }
        }

        private void SafeUi(Action action)
        {
            try { action(); }
            catch (Exception e) { Report(Describe(e)); }
        }

        private void RefreshStatus(bool sample = false)
        {
            try
            {
                if (sample)
                {
                    apache.SampleStatus();
                    db.SampleStatus();
                    if (++conflictTick % 3 == 0) ProbeStoppedConflicts();
                }
                else if (!Preview)
                {
                    ProbeStoppedConflicts();
                }
                var active = !closing && pending.IsCompleted;
                var web = apache.Status();
                var sql = db.Status();
                var hasApache = apache.HasProcesses;
                var hasDb = db.HasProcesses;
                if (hasApache) { serverConflicts[0] = null; serverFailures[0] = null; }
                if (hasDb) { serverConflicts[1] = null; serverFailures[1] = null; }
                view.SetServer(0, web, hasApache, active, settings.ApachePort, serverConflicts[0]);
                view.SetServer(1, sql, hasDb, active, settings.MariaDbPort, serverConflicts[1]);
                view.SetBusy(!active);
                trayMenu.Items["StartAll"].Enabled = active && (!hasApache || !hasDb);
                trayMenu.Items["StopAll"].Enabled = active && (hasApache || hasDb);
                bool apacheFailed = serverConflicts[0] != null || serverFailures[0] != null || apache.UnexpectedExit;
                bool dbFailed = serverConflicts[1] != null || serverFailures[1] != null || db.UnexpectedExit;
                var state = TrayStatus.Map(web, sql, apacheFailed, dbFailed);
                string errorDetail = serverConflicts[0] ?? serverConflicts[1] ?? serverFailures[0] ?? serverFailures[1];
                view.SetServerSummary(state, errorDetail);
                string tooltip = TrayStatus.FormatTooltip(state, text, errorDetail);
                if (lastTrayState != state)
                {
                    tray.Icon = trayIcons[state];
                    lastTrayState = state;
                }
                if (!string.Equals(lastTrayTooltip, tooltip, StringComparison.Ordinal))
                {
                    tray.Text = tooltip;
                    lastTrayTooltip = tooltip;
                }
            }
            catch (Exception e) { timer.Stop(); Report(Describe(e)); }
        }

        private void ProbeStoppedConflicts()
        {
            serverConflicts[0] = apache.DetectStoppedPortConflict();
            serverConflicts[1] = db.DetectStoppedPortConflict();
        }

        private void Exit()
        {
            forceExit = true;
            Close();
        }

        private async void StopBeforeClose(object sender, FormClosingEventArgs e)
        {
            if (canClose) return;
            e.Cancel = true;
            if (closing) return;
            if (!forceExit && e.CloseReason == CloseReason.UserClosing && settings.CloseToTray)
            {
                Hide();
                return;
            }
            closing = true;
            closingToken.Cancel();
            RefreshStatus();
            await Task.Yield();
            await pending;
            try { await Both(() => StopCheckedAsync(apache), () => StopCheckedAsync(db)); }
            catch (Exception failure) { ExitCode = 1; log.Write("Error: " + Describe(failure)); }
            timer.Stop();
            canClose = true;
            Close();
        }

        private void OpenLog(string relative)
        {
            var path = Path.Combine(folder, relative);
            if (!File.Exists(path)) MessageBox.Show(this, text.Get("MissingLog"), Text);
            else OpenWithShell(path);
        }

        private static void OpenWithShell(string path)
        {
            using (Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true })) { }
        }

        private string Describe(Exception e) => ComponentFailure.Describe(e, folder, settings, text);

        private void Report(string message)
        {
            log.Write("Error: " + message);
            if (!closing)
            {
                if (Visible) MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                else MessageBox.Show(message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !resourcesDisposed)
            {
                resourcesDisposed = true;
                if (!Preview) SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                activationWait?.Unregister(null);
                testExitWait?.Unregister(null);
                timer.Dispose();
                closingToken.Dispose();
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
                trayMenu?.Dispose();
                logs?.Dispose();
                base.Dispose(disposing);
                if (trayIcons != null) foreach (var icon in trayIcons.Values) icon.Dispose();
                appIcon?.Dispose();
            }
            else base.Dispose(disposing);
        }
    }
}
