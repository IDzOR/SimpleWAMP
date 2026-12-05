using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SimpleWamp.Core;
using Microsoft.Win32;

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
        private readonly Icon appIcon;
        private readonly Icon[] trayIcons;
        private readonly NotifyIcon tray;
        private readonly CancellationTokenSource closingToken = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 750 };
        private LauncherView view;
        private UiTheme theme;
        private ContextMenuStrip trayMenu, logs;
        private RegisteredWaitHandle activationWait, testExitWait;
        private Task pending = Task.CompletedTask;
        private bool closing, forceExit, canClose, resourcesDisposed;
        private TrayState? lastTrayState;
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
            appIcon = TrayMenu.ReadAppIcon();
            if (!Preview)
            {
                trayIcons = new[] { TrayMenu.ReadIcon("stopped"), TrayMenu.ReadIcon("running"), TrayMenu.ReadIcon("transition") };
                tray = new NotifyIcon();
                tray.DoubleClick += (_, __) => ShowWindow();
            }
            SuspendLayout();
            Icon = appIcon;
            Text = "SimpleWAMP";
            StartPosition = Preview ? FormStartPosition.Manual : FormStartPosition.CenterScreen;
            if (Preview)
            {
                AutoScaleMode = AutoScaleMode.None;
                Location = new Point(-16000, -16000);
                ShowInTaskbar = false;
            }
            else
            {
                AutoScaleDimensions = new SizeF(96, 96);
                AutoScaleMode = AutoScaleMode.Dpi;
                MinimumSize = new Size(592, 438);
            }
            ClientSize = new Size(Px(640), Px(474));
            RebuildView(Page.General);
            ResumeLayout(true);
            if (!Preview)
            {
                timer.Tick += (_, __) => RefreshStatus(sample: true);
                FormClosing += StopBeforeClose;
                RefreshStatus();
            }
        }

        private bool Preview => previewScale != 0;
        private int Px(int units) => (int)Math.Round(units * (Preview ? previewScale : 1));
        protected override bool ShowWithoutActivation => Preview;

        internal void Run()
        {
            using (var context = new ApplicationContext())
            {
                // Application.Run(Form) always shows its main form at startup. Bind the lifetime
                // to this form after the pump starts, without showing it if starting in the tray.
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
            Show(); // Off-screen: WinForms creates all native child handles; no service or tray is started.
            var size = new Size(Px(640), Px(474));
            ClientSize = size;
            view.SetServer(0, ServerStatus.Running, true, true);
            view.SetServer(1, ServerStatus.Stopped, false, true);
            foreach (Page page in Enum.GetValues(typeof(Page)))
            {
                view.ShowPage(page);
                PerformLayout();
                view.PerformLayout();
                using (var bitmap = new Bitmap(size.Width, size.Height))
                {
                    view.DrawToBitmap(bitmap, new Rectangle(Point.Empty, size));
                    if (bitmap.GetPixel(Px(4), Px(4)).ToArgb() != theme.Sidebar.ToArgb() ||
                        bitmap.GetPixel(Px(150), Px(4)).ToArgb() != theme.Background.ToArgb())
                        throw new InvalidDataException("Screenshot does not contain the expected sidebar and page background.");
                    bitmap.Save(Path.Combine(directory, $"{page.ToString().ToLowerInvariant()}-{settings.Theme}-{percent}-{settings.Language}.png"),
                        System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            Hide();
        }

        private void RebuildView(Page page)
        {
            SuspendLayout();
            bool replacingScaledView = view != null && IsHandleCreated;
            if (view != null) { Controls.Remove(view); view.Dispose(); }
            theme = UiTheme.FromSetting(settings.Theme);
            view = new LauncherView(folder, settings, text, theme, Dispatch, appIcon,
                previewScale, replacingScaledView ? DeviceDpi / 96.0 : 1);
            Controls.Add(view);
            view.ShowPage(page);
            if (IsHandleCreated) theme.ApplyTitleBar(Handle);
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
            lastTrayState = null;
            ResumeLayout(true);

            void AddLog(string key, string path) => logs.Items.Add(text.Get(key), null, (_, __) => SafeUi(() => OpenLog(path)));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            theme?.ApplyTitleBar(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x001A && m.LParam != IntPtr.Zero &&
                string.Equals(Marshal.PtrToStringUni(m.LParam), "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                QueueSystemThemeRefresh();
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => QueueSystemThemeRefresh();

        private void QueueSystemThemeRefresh()
        {
            // SystemEvents may run on another thread. Read the registry afresh on the UI thread.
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
            ApplyCurrentTheme(); // Catch a change between initial construction and handle creation.
            activationWait = Watch(ui, activation, () =>
            {
                log.Write("Activation UI callback entered");
                try { ShowWindow(); }
                finally { LogWindowState("Activation post-state"); }
            }, traceActivation: true);
            if (testExit != null) testExitWait = Watch(ui, testExit, Exit);
            tray.Visible = true;
            timer.Start();
            BeginOperation(async () =>
            {
                foreach (string message in startupWarnings)
                    MessageBox.Show(message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                try
                {
                    if (settings.AutoStart) await StartBothAsync();
                }
                finally
                {
                    // A missing PHP alias is advisory: never gate auto-start on dismissing this dialog.
                    if (!closing && phpWarning != null)
                        MessageBox.Show(Visible ? this : null, phpWarning, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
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
            // Restore the native window even if WinForms' managed state is out of sync.
            if (IsIconic(hwnd)) NativeShowWindow(hwnd, 9); // SW_RESTORE
            else if (!IsWindowVisible(hwnd)) NativeShowWindow(hwnd, 5); // SW_SHOW
            Activate(); // Foreground focus is best-effort; visibility does not depend on it.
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
                    case "Save":
                        view.ClearSaved();
                        if (view.TryReadSettings(out var chosen, out var error)) BeginOperation(() => SaveAsync(chosen));
                        else Report(error);
                        break;
                    case "OpenLocalhost": OpenWithShell(Localhost); break;
                    case "PhpMyAdmin": OpenWithShell(Localhost + "phpmyadmin/"); break;
                    case "OpenRoot": OpenWithShell(Configuration.ResolveRoot(folder, settings.RootDirectory)); break;
                    case "GitHub": OpenWithShell("https://github.com/IDzOR/SimpleWAMP"); break;
                    case "Logs":
                        var button = view.Controls.Find("Logs", true).Single();
                        logs.Show(button, new Point(0, button.Height));
                        break;
                    case "Show": ShowWindow(); break;
                    case "Exit": Exit(); break;
                }
            });
        }

        private Task ToggleAsync(ServerController server) => server.HasProcesses ? StopCheckedAsync(server) : Start(server);
        private Task Start(ServerController server) => server.StartAsync(closingToken.Token);
        private Task StartBothAsync() => Both(() => Start(apache), () => Start(db));

        private async Task StopCheckedAsync(ServerController server)
        {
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

        private async Task SaveAsync(LauncherSettings choice)
        {
            var restart = SettingsRestartPlan.ForSave(folder, settings, choice, apache.HasProcesses, db.HasProcesses,
                apache.Status() == ServerStatus.Running);
            var fallback = new List<string>();
            try
            {
                await Both(() => restart.StopApache ? StopCheckedAsync(apache) : Task.CompletedTask,
                    () => restart.RestartMariaDb ? StopCheckedAsync(db) : Task.CompletedTask);
                closingToken.Token.ThrowIfCancellationRequested();
                Configuration.Save(folder, choice, Encoding.Default, fallback.Add, phpFolder);
            }
            catch
            {
                if (!closing)
                    await RunSafely(() => Both(() => restart.StopApache && !apache.HasProcesses ? Start(apache) : Task.CompletedTask,
                        () => restart.RestartMariaDb && !db.HasProcesses ? Start(db) : Task.CompletedTask));
                throw;
            }

            bool languageChanged = settings.Language != choice.Language;
            settings = choice;
            if (languageChanged) text = Localizer.Load(folder, settings.Language);
            apache.Reconfigure(settings.ApachePort, text);
            db.Reconfigure(settings.MariaDbPort, text);
            if (languageChanged) RebuildView(view.CurrentPage);
            else
            {
                view.ShowStoredRoot(settings.RootDirectory);
                ApplyCurrentTheme();
            }
            RefreshStatus();
            await Both(() => restart.ReloadApache ? apache.RestartApacheAsync(closingToken.Token) :
                restart.StopApache ? Start(apache) : Task.CompletedTask,
                () => restart.RestartMariaDb ? Start(db) : Task.CompletedTask);
            if (!closing)
            {
                view.ShowSaved();
                foreach (string name in fallback)
                {
                    var message = text.Format("AnsiTemplate", name);
                    log.Write("Warning: " + message);
                    MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private async void BeginOperation(Func<Task> action)
        {
            if (closing || !pending.IsCompleted) return;
            pending = RunSafely(action);
            RefreshStatus();
            await pending;
            if (!closing) RefreshStatus();
        }

        private async Task RunSafely(Func<Task> action)
        {
            await Task.Yield(); // Assign pending before an operation can display a modal dialog.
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
                if (sample) { apache.SampleStatus(); db.SampleStatus(); }
                var active = !closing && pending.IsCompleted;
                var web = apache.Status();
                var sql = db.Status();
                var hasApache = apache.HasProcesses;
                var hasDb = db.HasProcesses;
                view.SetServer(0, web, hasApache, active);
                view.SetServer(1, sql, hasDb, active);
                view.SetBusy(!active);
                trayMenu.Items["StartAll"].Enabled = active && (!hasApache || !hasDb);
                trayMenu.Items["StopAll"].Enabled = active && (hasApache || hasDb);
                var state = TrayMenu.StateOf(web, sql);
                if (lastTrayState != state)
                {
                    tray.Icon = trayIcons[(int)state];
                    var label = text.Get("Tray" + state);
                    tray.Text = label.Substring(0, Math.Min(label.Length, 63));
                    lastTrayState = state;
                }
            }
            catch (Exception e) { timer.Stop(); Report(Describe(e)); }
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
                if (trayIcons != null) foreach (var icon in trayIcons) icon.Dispose();
                appIcon?.Dispose();
            }
            else base.Dispose(disposing);
        }
    }
}
