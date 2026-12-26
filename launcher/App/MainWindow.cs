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
        private readonly string folder, phpWarning;
        private readonly PhpRuntime phpRuntime;
        private LauncherSettings settings;
        private Localizer text;
        private readonly LauncherLog log;
        private readonly ServerController apache, db;
        private readonly EventWaitHandle activation, testExit;
        private readonly IReadOnlyList<string> startupWarnings;
        private readonly double previewScale;
        private readonly int? testDpiOverride;
        private readonly Icon appIcon;
        private IntPtr windowSmallIcon, windowBigIcon;
        private int appliedIconDpi;
        private readonly Dictionary<TrayState, Icon> trayIcons;
        private readonly NotifyIcon tray;
        private readonly CancellationTokenSource closingToken = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 750 };
        private LauncherView view;
        private UiTheme theme;
        private ContextMenuStrip trayMenu, logs;
        private const float MenuFontPxAt100 = 12f;
        private Font trayMenuFont, logsMenuFont;
        private RegisteredWaitHandle activationWait, testExitWait;
        private Task pending = Task.CompletedTask;
        private Task download = Task.CompletedTask;
        private CancellationTokenSource downloadToken;
        private readonly string[] serverConflicts = new string[2];
        private readonly string[] serverFailures = new string[2];
        private readonly HashSet<string> loggedOverflows = new HashSet<string>(StringComparer.Ordinal);
        private int conflictTick;
        private double currentScale = 1.0;
        private bool closing, forceExit, canClose, resourcesDisposed;
        private TrayState? lastTrayState;
        private string lastTrayTooltip;
        private string errorNotice;
        internal int ExitCode { get; private set; }

        internal MainWindow(string folder, LauncherSettings settings, Localizer text, LauncherLog log,
            ServerController apache, ServerController db, EventWaitHandle activation,
            IReadOnlyList<string> startupWarnings, EventWaitHandle testExit = null, double previewScale = 0,
            PhpRuntime phpRuntime = null, string phpWarning = null)
        {
            this.folder = folder;
            this.phpRuntime = phpRuntime;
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
                tray.MouseDown += (_, e) =>
                {
                    if (e.Button != MouseButtons.Right) return;
                    // NotifyIcon places its context menu on right-button release, before Opening.
                    // Finish the new DPI layout now so that placement sees the new dimensions.
                    UpdateTrayMenuFont();
                    trayMenu.PerformLayout();
                };
                tray.DoubleClick += (_, __) => ShowWindow();
            }

            SuspendLayout();
            Icon = appIcon;
            Text = "SimpleWAMP";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            SizeGripStyle = SizeGripStyle.Hide;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = Preview ? FormStartPosition.Manual : FormStartPosition.CenterScreen;
            if (Preview)
            {
                Location = new Point(-16000, -16000);
                ShowInTaskbar = false;
            }
            ClientSize = new Size(Px(LauncherView.LogicalWidth), Px(LauncherView.LogicalHeight));
            WindowDrag.Attach(this);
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
            if (percent == 100 && settings.Language == "cs")
            {
                var menusDir = Path.Combine(directory, "menus");
                Directory.CreateDirectory(menusDir);
                theme.CaptureMenu(logs, Path.Combine(menusDir, "logs-" + settings.Theme + ".png"));
                theme.CaptureMenu(trayMenu, Path.Combine(menusDir, "tray-" + settings.Theme + ".png"));
            }
            var size = new Size(Px(LauncherView.LogicalWidth), Px(LauncherView.LogicalHeight));
            ClientSize = size;
            view.Bounds = new Rectangle(Point.Empty, size);
            view.ApplyLayout(theme, currentScale);
            view.SetServer(0, ServerStatus.Running, true, true, settings.ApachePort, null, failed: false);
            view.SetServer(1, ServerStatus.Stopped, false, true, settings.MariaDbPort, null, failed: false);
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
                        bitmap.GetPixel(Px(4), size.Height - Px(4)).ToArgb() != theme.Bar.ToArgb() ||
                        bitmap.GetPixel(Px(LauncherView.RailLogicalWidth + 6), Px(4)).ToArgb() != theme.Page.ToArgb() ||
                        bitmap.GetPixel(size.Width - Px(4), size.Height - Px(4)).ToArgb() != theme.Page.ToArgb())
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
            view = new LauncherView(folder, settings, text, theme, Dispatch, currentScale,
                new NativeFolderPicker(message => log?.Write(message)), Preview ? (Func<ServerKind, int, PortProbeResult>)null : ProbeSettingsPort,
                message => log?.Write(message), Preview);
            view.PhpActionRequested += HandlePhpAction;
            view.SettingRequested += change =>
            {
                var choice = settings.Clone();
                change(choice);
                RequestApplySettings(choice, null);
            };
            view.SettingsApplyRequested += RequestApplySettings;
            view.NoticeDismissed += () => view.HideNotice();
            view.NoticeVisibilityChanged += _ => OnNoticeVisibilityChanged();
            view.PageChanged += currentPage =>
            {
                CheckAndLogTextOverflows();
                if (!Preview && !closing && pending.IsCompleted && currentPage == Page.Settings) view.RecoverSavedRoot();
            };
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
            UiFonts.DisposeOwned(ref trayMenuFont);
            trayMenu.Opening += (_, __) => UpdateTrayMenuFont();
            logs?.Dispose();
            UiFonts.DisposeOwned(ref logsMenuFont);
            logs = new ContextMenuStrip();
            logs.Opening += (_, __) => UpdateLogsMenuFont();
            AddLog("ApacheError", LogFiles.ApacheError);
            AddLog("ApacheAccess", LogFiles.ApacheAccess);
            AddLog("PhpError", LogFiles.PhpError);
            AddLog("MariaDbError", LogFiles.MariaDbError);
            AddLog("ApacheConsole", LogFiles.ApacheConsole);
            AddLog("MariaDbConsole", LogFiles.MariaDbConsole);
            AddLog("LauncherLog", LogFiles.Launcher);
            theme.ApplyMenu(logs);
            UpdateLogsMenuFont();

            void AddLog(string key, string path) => logs.Items.Add(text.Get(key), null, (_, __) => SafeUi(() => OpenLog(path)));
        }

        private void UpdateLogsMenuFont()
        {
            if (logs == null) return;
            UiFonts.Replace(ref logsMenuFont, logs, MenuFontPxAt100, currentScale);
            int extra = UiScale.LogsRowExtraHeight(currentScale);
            foreach (ToolStripItem item in logs.Items)
            {
                item.AutoSize = extra == 0;
                if (extra != 0)
                {
                    var minimum = item.GetPreferredSize(Size.Empty);
                    item.Size = new Size(minimum.Width, minimum.Height + extra);
                }
            }
            logs.PerformLayout();
        }

        private void UpdateTrayMenuFont()
        {
            // Preview captures use the requested scale; the real tray follows the cursor's monitor,
            // which can differ from the main window (including a hidden/minimized main window).
            int dpi = Preview ? 96 : QueryCursorMonitorDpi();
            float sizePx = UiFontPolicy.TrayMenuSizePx(MenuFontPxAt100, dpi, previewScale);
            UiFonts.Replace(ref trayMenuFont, trayMenu, sizePx, 1.0);
        }

        private static int QueryCursorMonitorDpi()
        {
            try
            {
                var cursor = Cursor.Position;
                var monitor = MonitorFromPoint(new NativePoint { X = cursor.X, Y = cursor.Y }, 2); // MONITOR_DEFAULTTONEAREST
                if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out uint dpiX, out _) == 0 && dpiX >= 96 && dpiX <= 480)
                    return (int)dpiX; // MDT_EFFECTIVE_DPI
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            return 96;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X, Y; }

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        [DllImport("shcore.dll", ExactSpelling = true)]
        private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        protected override void CreateHandle()
        {
            base.CreateHandle();
            // Form.CreateHandle calls UpdateWindowIcon() after OnHandleCreated, which overwrites WM_SETICON
            // with Form.Icon; re-apply our DPI-matched alpha HICONs after base.CreateHandle so they win.
            if (!Preview && IsHandleCreated)
                ApplyWindowIcons(QueryWindowDpi(Handle), force: true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            theme?.ApplyTitleBar(Handle);
            if (!Preview)
            {
                int dpi = QueryWindowDpi(Handle);
                ApplyWindowIcons(dpi);
                ApplyWindowScale(dpi, suggestedRect: null);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!Preview)
            {
                int dpi = QueryWindowDpi(Handle);
                ApplyWindowScale(dpi, suggestedRect: null);
                ApplyWindowIcons(dpi, force: true);
                log?.Write(string.Format(CultureInfo.InvariantCulture,
                    "First render scale: {0:0.00} (windowDpi={1}, testOverride={2}, client={3}x{4})",
                    currentScale, dpi, testDpiOverride?.ToString(CultureInfo.InvariantCulture) ?? "none",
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
            const int WM_SYSCOMMAND = 0x0112;
            const int SC_MINIMIZE = 0xF020;
            if (m.Msg == WM_SYSCOMMAND && (m.WParam.ToInt64() & 0xFFF0) == SC_MINIMIZE && CanMinimizeToTray)
            {
                HideToTray();
                m.Result = IntPtr.Zero;
                return;
            }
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
            // Shell minimize paths can set the iconic state directly instead of sending SC_MINIMIZE.
            const int WM_SIZE = 0x0005;
            const int SIZE_MINIMIZED = 1;
            if (m.Msg == WM_SIZE && m.WParam.ToInt64() == SIZE_MINIMIZED && CanMinimizeToTray)
                BeginInvoke((Action)(() =>
                {
                    if (CanMinimizeToTray && IsWindowVisible(Handle) && IsIconic(Handle)) HideToTray();
                }));
            if (m.Msg == WM_SETTINGCHANGE && m.LParam != IntPtr.Zero &&
                string.Equals(Marshal.PtrToStringUni(m.LParam), "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                QueueSystemThemeRefresh();
        }

        private void ApplyWindowScale(int windowDpi, NativeRect? suggestedRect)
        {
            currentScale = UiScale.Resolve(windowDpi, testDpiOverride, previewScale);
            UpdateLogsMenuFont();
            int effectiveFrameDpi = windowDpi > 0 ? windowDpi : 96;
            ApplyWindowIcons(effectiveFrameDpi);
            MeasureFrameForDpi(effectiveFrameDpi, out int frameW, out int frameH);
            int logicalH = view != null ? view.RequiredLogicalHeight : LauncherView.LogicalHeight;
            UiScale.ComputeWindowSizeForDpi(LauncherView.LogicalWidth, logicalH,
                effectiveFrameDpi, testDpiOverride, previewScale, frameW, frameH,
                out int targetClientW, out int targetClientH, out int targetWindowW, out int targetWindowH);

            // Use Windows' DPI-change position, never a suggested size inconsistent with the fixed client size.
            if (suggestedRect.HasValue)
            {
                var suggested = suggestedRect.Value;
                SetWindowPos(Handle, IntPtr.Zero, suggested.Left, suggested.Top, targetWindowW, targetWindowH,
                    0x0014); // SWP_NOZORDER | SWP_NOACTIVATE
            }
            if (UiScale.NeedsClientCorrection(ClientSize.Width, ClientSize.Height, targetClientW, targetClientH, 0,
                out int width, out int height)) ClientSize = new Size(width, height);
            if (view != null)
            {
                view.Bounds = new Rectangle(Point.Empty, ClientSize);
                view.ApplyLayout(theme, currentScale);
                CheckAndLogTextOverflows();
            }
        }

        private void OnNoticeVisibilityChanged()
        {
            if (!Preview && IsHandleCreated) ApplyWindowScale(QueryWindowDpi(Handle), null);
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

        private void ApplyWindowIcons(int dpi, bool force = false)
        {
            if (Preview || !IsHandleCreated) return;
            int safeDpi = dpi > 0 ? dpi : 96;
            const int SmCxIcon = 11;
            const int SmCxSmIcon = 49;
            const int WmSetIcon = 0x0080;
            if (appliedIconDpi == safeDpi && windowSmallIcon != IntPtr.Zero && windowBigIcon != IntPtr.Zero)
            {
                if (force)
                {
                    SendMessage(Handle, WmSetIcon, IntPtr.Zero, windowSmallIcon);
                    SendMessage(Handle, WmSetIcon, (IntPtr)1, windowBigIcon);
                }
                return;
            }
            int smallSize = QuerySystemMetricForDpi(SmCxSmIcon, safeDpi, 16);
            int bigSize = QuerySystemMetricForDpi(SmCxIcon, safeDpi, 32);
            IntPtr nextSmall = BrandIcons.CreateAppIconHandle(smallSize);
            IntPtr nextBig;
            try
            {
                nextBig = BrandIcons.CreateAppIconHandle(bigSize);
            }
            catch
            {
                if (nextSmall != IntPtr.Zero) BrandIcons.DestroyIcon(nextSmall);
                throw;
            }
            SendMessage(Handle, WmSetIcon, IntPtr.Zero, nextSmall);
            SendMessage(Handle, WmSetIcon, (IntPtr)1, nextBig);
            if (windowSmallIcon != IntPtr.Zero) BrandIcons.DestroyIcon(windowSmallIcon);
            if (windowBigIcon != IntPtr.Zero) BrandIcons.DestroyIcon(windowBigIcon);
            windowSmallIcon = nextSmall;
            windowBigIcon = nextBig;
            appliedIconDpi = safeDpi;
        }

        private static int QuerySystemMetricForDpi(int index, int dpi, int fallback)
        {
            try
            {
                int value = GetSystemMetricsForDpi(index, (uint)Math.Max(96, dpi));
                if (value > 0) return value;
            }
            catch (EntryPointNotFoundException) { /* Pre-1607 fallback. */ }
            int legacy = GetSystemMetrics(index);
            return legacy > 0 ? legacy : fallback;
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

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
            // Advisory startup & PHP-path warnings are non-modal so Exit/logoff is never blocked.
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

        private bool CanMinimizeToTray => !closing && IsHandleCreated && tray?.Visible == true &&
            LauncherSettings.ShouldHideOnMinimize(settings);

        private void HideToTray()
        {
            view?.RevertPortDrafts();
            Hide();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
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
                    case "RestartMariaDb": BeginOperation(RestartMariaDbAsync); break;
                    case "StartAll": BeginOperation(StartBothAsync); break;
                    case "StopAll": BeginOperation(() => Both(() => StopCheckedAsync(apache), () => StopCheckedAsync(db))); break;
                    case "OpenLocalhost": OpenWithShell(Localhost); break;
                    case "PhpMyAdmin": OpenWithShell(Localhost + "phpmyadmin/"); break;
                    case "OpenRoot": OpenWithShell(Configuration.ResolveRoot(folder, settings.RootDirectory)); break;
                    case "GitHub": OpenWithShell("https://github.com/IDzOR/SimpleWAMP"); break;
                    case "Logs":
                        var anchor = view.LogsAnchor;
                        UpdateLogsMenuFont();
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
                if (!server.HasProcesses) RefreshConfiguration(server.Kind);
                await server.StartAsync(closingToken.Token);
            }
            catch (PortConflictException conflict)
            {
                // Show the port conflict inline in the affected server card (not a blocking dialog).
                log.Write("Warning: " + conflict.Message);
                serverConflicts[idx] = conflict.ShortMessage;
                serverFailures[idx] = conflict.ShortMessage;
                if (!closing)
                {
                    if (!propagateConflict) view.SetPortConflictStatus(server.Kind, conflict.ShortMessage);
                    RefreshStatus();
                }
                if (propagateConflict) throw;
            }
            catch (MissingDatabaseDataException missing) when (!propagateConflict)
            {
                serverFailures[idx] = missing.Message;
                log.Write("Warning: " + missing.Message);
                if (!closing)
                {
                    view.ShowNotice(missing.Message);
                    if (!Visible)
                        tray.ShowBalloonTip(6000, Text, missing.Message.Substring(0, Math.Min(missing.Message.Length, 250)), ToolTipIcon.Warning);
                    RefreshStatus();
                }
            }
            catch (OperationCanceledException) when (closing) { throw; }
            catch (Exception failure)
            {
                serverFailures[idx] = Describe(failure);
                if (!closing) RefreshStatus();
                throw;
            }
        }

        // A component folder replaced while the launcher is open no longer has its generated configuration.
        private void RefreshConfiguration(ServerKind kind)
        {
            var php = phpRuntime.Resolve(settings.PhpBranch);
            try { Configuration.GenerateFor(kind, folder, settings, System.Text.Encoding.Default, null, phpRuntime.PackageAlias, php); }
            catch (Exception e) when (Configuration.IsIoError(e) && HasConfiguration())
            {
                log.Write("Warning: keeping the previous configuration: " + e.Message);
            }

            bool HasConfiguration()
            {
                var layout = new PackageLayout(folder);
                return kind == ServerKind.MariaDb ? File.Exists(layout.At(PackageLayout.Relative.MariaDbIni))
                    : File.Exists(layout.At(PackageLayout.Relative.ApacheConf)) && File.Exists(php?.IniPath ?? layout.At(PackageLayout.Relative.PhpIni));
            }
        }

        private Task StartBothAsync() => Both(() => Start(apache), () => Start(db));

        private async Task RestartMariaDbAsync()
        {
            if (db.Status() != ServerStatus.Running) return;
            log.Write("MariaDB: restarting");
            try
            {
                await db.RunRestartAsync(async () =>
                {
                    RefreshStatus();
                    await StopCheckedAsync(db);
                    closingToken.Token.ThrowIfCancellationRequested();
                    await Start(db, propagateConflict: true);
                });
                if (!closing) RefreshStatus();
            }
            catch (PortConflictException conflict)
            {
                // Port conflict already recorded inline in MariaDB card by Start(db, propagateConflict: true).
                if (!closing)
                {
                    var status = ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.Overview, RestartFailureKind.PortConflict, conflict.ShortMessage);
                    if (status.ShowMessage) view.SetPortConflictStatus(ServerKind.MariaDb, status.Message);
                    RefreshStatus();
                }
            }
            catch (OperationCanceledException) when (closing) { throw; }
            catch (Exception failure)
            {
                string described = Describe(failure);
                serverFailures[1] = described;
                if (!closing)
                {
                    var status = ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.Overview, RestartFailureKind.Generic, described);
                    if (status.ShowMessage) view.SetGlobalStatus(status.Kind, status.Message);
                    RefreshStatus();
                }
                throw;
            }
        }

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

        private PortProbeResult ProbeSettingsPort(ServerKind service, int port)
        {
            // Check owners first (including IPv6); avoid connecting to an owned database listener.
            int? pid = Ports.ListeningOwner(port);
            if (!pid.HasValue && Ports.IsAvailable(port)) return new PortProbeResult(PortProbeState.Free);
            if (!pid.HasValue) pid = Ports.ListeningOwner(port); // A listener can appear during the availability check.
            bool own = pid.HasValue && (service == ServerKind.Apache ? apache : db).OwnsListener(pid.Value);
            return new PortProbeResult(PortProbeState.Occupied, pid,
                !own ? Ports.IdentifyConflict(port, pid).Executable : null, own);
        }

        private void RequestApplySettings(LauncherSettings choice, string fallbackRoot)
        {
            if (Preview || closing || !pending.IsCompleted) return;
            int visit = view.SettingsVisit;
            BeginOperation(() => ApplyOneSettingChangeAsync(choice, visit, fallbackRoot));
        }

        private async Task ApplyOneSettingChangeAsync(LauncherSettings choice, int visit, string fallbackRoot)
        {
            var runtime = new WindowSettingsRuntime(this, visit, choice);
            try
            {
                var previous = settings;
                var result = await SettingsApplier.TryApplyAsync(folder, previous, choice, runtime, closingToken.Token);
                if (closing) return;
                if (await RestorePhpAsync(previous, choice, result, visit)) return;
                if (result.Succeeded)
                {
                    log.Write("Settings applied");
                    if (fallbackRoot == null)
                        view.SetApplyStatus(SettingsStatusKind.Applied, text.Get("Applied"), visit);
                    else
                    {
                        string restored = text.Format("SavedRootFallback", fallbackRoot);
                        log.Write(restored);
                        view.SetApplyStatus(SettingsStatusKind.Reverted, restored, visit);
                    }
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
                    // Only a conflict on the saved port belongs to the service's live status.
                    var conflictService = result.Committed ? ExtractSingleConflictService(result.Failure) : null;
                    view.ShowApplyFailure(settings, text, statusMessage, visit, result.Committed, conflictService);
                    RefreshStatus();
                }
            }
            catch (OperationCanceledException) when (closing) { }
        }

        private void HandlePhpAction(PhpAction action, string branch)
        {
            if (Preview || closing) return;
            switch (action)
            {
                case PhpAction.Use:
                    var choice = settings.Clone();
                    choice.PhpBranch = branch;
                    RequestApplySettings(choice, null);
                    break;
                case PhpAction.Blocked: view.SetGlobalStatus(SettingsStatusKind.Reverted, text.Get("PhpSwitchFirst")); break;
                case PhpAction.Download: if (download.IsCompleted) download = DownloadPhpAsync(branch); break;
                case PhpAction.Cancel: downloadToken?.Cancel(); break;
                case PhpAction.Delete: SafeUi(() => DeletePhp(branch)); break;
            }
        }

        // Runs beside server operations: a slow connection must not block starting and stopping.
        private async Task DownloadPhpAsync(string branch)
        {
            using (downloadToken = CancellationTokenSource.CreateLinkedTokenSource(closingToken.Token))
            {
                string error = null;
                bool cancelled = false;
                view.Php.DownloadStarted(branch);
                view.RefreshPhpState();
                try
                {
                    log.Write("PHP " + branch + ": download started");
                    var ui = SynchronizationContext.Current;
                    int shown = -1;
                    await PhpDownloader.InstallAsync(folder, branch, testExit == null ? null : Environment.GetEnvironmentVariable(PhpDownloader.TestIndexVariable),
                        (received, total) =>
                        {
                            int percent = (int)(received * 100 / total);
                            if (Interlocked.Exchange(ref shown, percent) != percent)
                                ui.Post(_ => { if (!IsDisposed && view.Php.DownloadProgress(received, total)) view.RefreshPhpState(); }, null);
                        }, log, downloadToken.Token);
                }
                catch (OperationCanceledException) when (downloadToken.IsCancellationRequested) { cancelled = true; }
                catch (Exception e)
                {
                    log.Write("Warning: PHP " + branch + " was not downloaded: " + e.Message + (e.InnerException == null ? "" : " " + e.InnerException.Message));
                    error = PhpDownloader.Describe(e, text);
                }
                if (closing) return;
                view.Php.DownloadEnded(error);
                view.RescanPhp();
                if (cancelled) view.SetGlobalStatus(SettingsStatusKind.Reverted, text.Get("PhpDownloadCancelled"));
                else if (error == null) view.SetGlobalStatus(SettingsStatusKind.Applied, text.Get("PhpDownloaded"));
            }
        }

        private void DeletePhp(string branch)
        {
            if (!pending.IsCompleted) return;
            view.RescanPhp(); // The folders may have changed since the page was drawn.
            var php = view.Php.Installation(branch);
            if (php == null || branch == view.Php.ActiveBranch) return;
            try { ComponentInstaller.Remove(folder, php.Folder); }
            catch (Exception e) when (Configuration.IsIoError(e))
            {
                log.Write("Warning: " + php.FolderName + " was not deleted: " + e.Message);
                view.Php.AskDelete(false);
                view.RescanPhp();
                view.SetGlobalStatus(SettingsStatusKind.Error, text.Format("PhpDeleteFailed", branch));
                return;
            }
            log.Write("Deleted " + php.FolderName + " (PHP " + php.Version + ")");
            view.Php.AskDelete(false);
            view.RescanPhp();
            view.SetGlobalStatus(SettingsStatusKind.Applied, text.Get("PhpDeleted"));
        }

        // A PHP that Apache cannot start must not leave the user without a working server.
        private async Task<bool> RestorePhpAsync(LauncherSettings previous, LauncherSettings choice, SettingsApplyResult result, int visit)
        {
            if (result.Succeeded || !result.Committed || previous.PhpBranch == choice.PhpBranch || result.Failure is PortConflictException) return false;
            var working = phpRuntime.Resolve(previous.PhpBranch);
            if (working == null || working.Php.Branch == choice.PhpBranch) return false;
            log.Write("PHP " + choice.PhpBranch + " did not start: " + Describe(result.Failure));
            var restored = settings.Clone();
            restored.PhpBranch = working.Php.Branch;
            var attempt = await SettingsApplier.TryApplyAsync(folder, settings, restored, new WindowSettingsRuntime(this, visit, restored), closingToken.Token);
            if (closing) return true;
            if (attempt.Succeeded && !apache.HasProcesses) await Start(apache);
            if (closing) return true;
            string message = text.Format("PhpRestored", choice.PhpBranch, working.Php.Branch);
            log.Write("Warning: " + message);
            view.ShowApplyFailure(settings, text, message, visit, true);
            view.ShowNotice(message);
            RefreshStatus();
            return true;
        }

        private static ServerKind? ExtractSingleConflictService(Exception failure)
        {
            if (failure is PortConflictException conflict) return conflict.Service;
            if (failure is AggregateException agg)
            {
                ServerKind? found = null;
                foreach (var inner in agg.Flatten().InnerExceptions)
                {
                    if (!(inner is PortConflictException innerConflict)) return null;
                    if (found.HasValue && found.Value != innerConflict.Service) return null;
                    found = innerConflict.Service;
                }
                return found;
            }
            return null;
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
            private readonly int visit;
            private readonly bool apachePortChanged, dbPortChanged;
            private bool configurationCommitted;
            internal WindowSettingsRuntime(MainWindow owner, int visit, LauncherSettings choice)
            {
                this.owner = owner;
                this.visit = visit;
                apachePortChanged = owner.settings.ApachePort != choice.ApachePort;
                dbPortChanged = owner.settings.MariaDbPort != choice.MariaDbPort;
            }
            public bool ApacheHasProcesses => owner.apache.HasProcesses;
            public bool MariaDbHasProcesses => owner.db.HasProcesses;
            public bool ApacheCanReload => owner.apache.Status() == ServerStatus.Running;
            public Task StopApacheAsync(CancellationToken cancel) => owner.StopCheckedAsync(owner.apache);
            public Task StartApacheAsync(CancellationToken cancel) => StartAfterApply(owner.apache, apachePortChanged);
            public Task ReloadApacheAsync(CancellationToken cancel) => owner.apache.RestartApacheAsync(cancel);
            public Task StopMariaDbAsync(CancellationToken cancel) => owner.StopCheckedAsync(owner.db);
            public Task StartMariaDbAsync(CancellationToken cancel) => StartAfterApply(owner.db, dbPortChanged);

            private async Task StartAfterApply(ServerController server, bool portChanged)
            {
                try { await owner.Start(server, propagateConflict: true); }
                catch (PortConflictException) when (portChanged && configurationCommitted)
                {
                    // The save succeeded. Start already published the conflict to the server card.
                }
            }

            public void SaveConfiguration(LauncherSettings choice, Action<string> ansiFallback) =>
                Configuration.Save(owner.folder, choice, System.Text.Encoding.Default, ansiFallback, owner.phpRuntime.PackageAlias,
                    php: owner.phpRuntime.Resolve(choice.PhpBranch));

            public void CommitLiveSettings(LauncherSettings choice, bool languageChanged)
            {
                owner.settings = choice;
                configurationCommitted = true;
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
                var status = ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.SettingsApply, notice, owner.text);
                if (status.ShowMessage)
                {
                    owner.view.SetApplyStatus(status.Kind, status.Message, visit);
                    owner.view.Update();
                    owner.log?.Write("Settings restarting: " + status.Message);
                }
            }
        }

        private async void BeginOperation(Func<Task> action)
        {
            if (closing || !pending.IsCompleted) return;
            if (errorNotice != null && view.NoticeMessage == errorNotice) view.HideNotice();
            errorNotice = null;
            pending = RunSafely(action);
            RefreshStatus();
            await pending;
            if (!closing) RefreshStatus();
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
                view.SetSettingsInputBlocked(!active);
                var web = apache.Status();
                var sql = db.Status();
                var hasApache = apache.HasProcesses;
                var hasDb = db.HasProcesses;
                if (hasApache) { serverConflicts[0] = null; serverFailures[0] = null; }
                if (hasDb) { serverConflicts[1] = null; serverFailures[1] = null; }
                bool apacheFailed = serverFailures[0] != null || apache.UnexpectedExit;
                bool dbFailed = serverFailures[1] != null || db.UnexpectedExit;
                view.SetServer(0, web, hasApache, active, settings.ApachePort, serverConflicts[0], apacheFailed);
                view.SetServer(1, sql, hasDb, active, settings.MariaDbPort, serverConflicts[1], dbFailed);
                trayMenu.Items["StartAll"].Enabled = active && (!hasApache || !hasDb);
                trayMenu.Items["StopAll"].Enabled = active && (hasApache || hasDb);
                bool trayApacheFailed = serverConflicts[0] != null || apacheFailed;
                bool trayDbFailed = serverConflicts[1] != null || dbFailed;
                var state = TrayStatus.Map(web, sql, trayApacheFailed, trayDbFailed);
                string errorDetail = serverConflicts[0] ?? serverConflicts[1] ?? serverFailures[0] ?? serverFailures[1];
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
            UpdateStoppedConflict(0, apache.DetectStoppedPortConflict());
            UpdateStoppedConflict(1, db.DetectStoppedPortConflict());
        }

        private void UpdateStoppedConflict(int idx, string detected)
        {
            if (detected == null && serverConflicts[idx] != null && serverFailures[idx] == serverConflicts[idx])
                serverFailures[idx] = null;
            serverConflicts[idx] = detected;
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
            if (LauncherSettings.ShouldHideOnClose(e.CloseReason == CloseReason.UserClosing, settings.CloseToTray, forceExit))
            {
                HideToTray();
                return;
            }
            view.RevertPortDrafts();
            closing = true;
            view.ShowClosing(text.Get("Closing"));
            closingToken.Cancel();
            RefreshStatus();
            await Task.Yield();
            await Task.WhenAll(pending, download);
            try { await Both(() => StopCheckedAsync(apache), () => StopCheckedAsync(db)); }
            catch (Exception failure) { ExitCode = 1; log.Write("Error: " + Describe(failure)); }
            timer.Stop();
            canClose = true;
            Close();
        }

        private void OpenLog(string relative)
        {
            var path = new PackageLayout(folder).At(relative);
            if (!File.Exists(path)) MessageBox.Show(this, text.Get("MissingLog"), Text);
            else OpenWithShell(path);
        }

        private static void OpenWithShell(string path)
        {
            using (Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true })) { }
        }

        private string Describe(Exception e) => ComponentFailure.Describe(e, folder, settings, text);

        // Never modal: a dialog would keep the operation pending, and with the window in the tray nobody may see it.
        private void Report(string message)
        {
            log.Write("Error: " + message);
            if (closing) return;
            errorNotice = message.Replace(Environment.NewLine, "  •  ");
            view.ShowNotice(errorNotice);
            if (!Visible) tray?.ShowBalloonTip(6000, Text, errorNotice.Substring(0, Math.Min(errorNotice.Length, 250)), ToolTipIcon.Error);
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
                UiFonts.DisposeOwned(ref trayMenuFont);
                UiFonts.DisposeOwned(ref logsMenuFont);
                base.Dispose(disposing);
                if (trayIcons != null) foreach (var icon in trayIcons.Values) icon.Dispose();
                if (windowSmallIcon != IntPtr.Zero) { BrandIcons.DestroyIcon(windowSmallIcon); windowSmallIcon = IntPtr.Zero; }
                if (windowBigIcon != IntPtr.Zero) { BrandIcons.DestroyIcon(windowBigIcon); windowBigIcon = IntPtr.Zero; }
                appIcon?.Dispose();
            }
            else base.Dispose(disposing);
        }
    }
}
