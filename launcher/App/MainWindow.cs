using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class MainWindow : Form
    {
        private readonly string folder;
        private readonly LauncherSettings settings;
        private readonly Localizer text;
        private readonly LauncherLog log;
        private readonly ServerController apache, db;
        private readonly EventWaitHandle activation;
        private readonly CancellationTokenSource closingToken = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly Label apacheStatus = new Label(), dbStatus = new Label();
        private readonly Button apacheButton = new Button(), dbButton = new Button();
        private readonly ToolStripMenuItem restart;
        private RegisteredWaitHandle activationWait;
        private Task pending = Task.CompletedTask;
        private bool closing, canClose;

        internal MainWindow(string folder, LauncherSettings settings, Localizer text, LauncherLog log,
            ServerController apache, ServerController db, EventWaitHandle activation)
        {
            this.folder = folder;
            this.settings = settings;
            this.text = text;
            this.log = log;
            this.apache = apache;
            this.db = db;
            this.activation = activation;
            Text = "SimpleWAMP";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(420, 145);
            MinimumSize = new Size(330, 165);

            var menu = new MenuStrip();
            var actions = new ToolStripMenuItem(text.Get("Action"));
            restart = new ToolStripMenuItem(text.Get("RestartApache"), null,
                (_, __) => BeginOperation(() => apache.RestartApacheAsync(closingToken.Token)));
            actions.DropDownItems.Add(restart);
            actions.DropDownItems.Add(text.Get("Exit"), null, (_, __) => Close());
            var logs = new ToolStripMenuItem(text.Get("Logs"));
            AddLog("ApacheError", LogFiles.ApacheError);
            AddLog("ApacheAccess", LogFiles.ApacheAccess);
            AddLog("PhpError", LogFiles.PhpError);
            AddLog("MariaDbError", LogFiles.MariaDbError);
            AddLog("ApacheConsole", LogFiles.ApacheConsole);
            AddLog("MariaDbConsole", LogFiles.MariaDbConsole);
            AddLog("LauncherLog", LogFiles.Launcher);
            menu.Items.Add(actions);
            menu.Items.Add(logs);
            MainMenuStrip = menu;

            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Padding = new Padding(12) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            AddRow(table, 0, "Apache", apacheStatus, apacheButton, apache);
            AddRow(table, 1, "MySQL", dbStatus, dbButton, db);
            Controls.Add(table);
            Controls.Add(menu);
            timer.Tick += (_, __) => RefreshStatus();
            Shown += (_, __) => OnFirstShown();
            FormClosing += StopBeforeClose;
            RefreshStatus();

            void AddLog(string key, string path) => logs.DropDownItems.Add(text.Get(key), null, (_, __) => OpenLog(path));
        }

        private void AddRow(TableLayoutPanel table, int row, string label, Label status, Button button, ServerController server)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            status.AutoSize = true;
            status.Anchor = AnchorStyles.Left;
            table.Controls.Add(status, 1, row);
            button.AutoSize = true;
            button.Anchor = AnchorStyles.Right;
            button.Click += (_, __) => BeginOperation(async () =>
            {
                if (!server.HasProcesses) await server.StartAsync(closingToken.Token);
                else if (!await server.StopAsync()) throw new InvalidOperationException(text.Format("StopFailed", server.Name));
            });
            table.Controls.Add(button, 2, row);
        }

        private void OnFirstShown()
        {
            activationWait = ThreadPool.RegisterWaitForSingleObject(activation, (_, __) =>
            {
                try { BeginInvoke((Action)ActivateWindow); }
                catch (InvalidOperationException) { /* The form was closed while activation arrived. */ }
            }, null, Timeout.Infinite, false);
            timer.Start();
            BeginOperation(async () =>
            {
                if (settings.AutoStart)
                    await Task.WhenAll(RunSafely(() => apache.StartAsync(closingToken.Token)), RunSafely(() => db.StartAsync(closingToken.Token)));
                if (!closing && settings.OpenBrowser && (!settings.AutoStart || apache.Status() == ServerStatus.Running))
                    OpenWithShell("http://localhost:" + settings.ApachePort + "/");
            });
        }

        private void ActivateWindow()
        {
            if (closing) return;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            log.Write("Activated existing window");
        }

        private async void BeginOperation(Func<Task> action)
        {
            if (closing || !pending.IsCompleted) return;
            // Disable clicks before any await, including modal error reporting from startup.
            apacheButton.Enabled = dbButton.Enabled = restart.Enabled = false;
            pending = RunSafely(action);
            RefreshStatus();
            await pending;
            if (!closing) RefreshStatus();
        }

        private async Task RunSafely(Func<Task> action)
        {
            // Return the task before opening a modal error dialog or pumping UI messages.
            await Task.Yield();
            try { await action(); }
            catch (OperationCanceledException) when (closing) { }
            catch (Exception e) { Report(e.Message); }
        }

        private void RefreshStatus()
        {
            try
            {
                var active = !closing && pending.IsCompleted;
                var apacheState = apache.Status();
                Update(apache, apacheState, apacheStatus, apacheButton, active);
                Update(db, db.Status(), dbStatus, dbButton, active);
                restart.Enabled = active && apacheState == ServerStatus.Running;
            }
            catch (Exception e)
            {
                timer.Stop();
                Report(e.Message);
            }
        }

        private void Update(ServerController server, ServerStatus state, Label status, Button button, bool active)
        {
            status.Text = "● " + text.Get(state.ToString());
            status.ForeColor = state == ServerStatus.Running ? Color.DarkGreen :
                state == ServerStatus.Stopped || state == ServerStatus.Unresponsive ? Color.DarkRed : Color.DarkGoldenrod;
            button.Text = text.Get(server.HasProcesses ? "Stop" : "Start");
            button.Enabled = active;
        }

        private async void StopBeforeClose(object sender, FormClosingEventArgs e)
        {
            if (canClose) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            closingToken.Cancel();
            RefreshStatus();
            // Queue closing after FormClosing has returned, even with no running servers.
            await Task.Yield();
            await pending;
            await RunSafely(async () => { await Task.WhenAll(apache.StopAsync(), db.StopAsync()); });
            timer.Stop();
            canClose = true;
            Close();
        }

        private void OpenLog(string relative)
        {
            var path = Path.Combine(folder, relative);
            try
            {
                if (!File.Exists(path)) MessageBox.Show(this, text.Get("MissingLog"), Text);
                else OpenWithShell(path);
            }
            catch (Exception e) { Report(e.Message); }
        }

        private static void OpenWithShell(string path)
        {
            using (Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true })) { }
        }

        private void Report(string message)
        {
            log.Write("Error: " + message);
            if (!closing) MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                activationWait?.Unregister(null);
                timer.Dispose();
                closingToken.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
