using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal enum TrayState { Stopped, Running, Transition }

    internal static class TrayMenu
    {
        internal static ContextMenuStrip Create(Localizer text, UiTheme theme, Action<string> action)
        {
            var menu = new ContextMenuStrip();
            Add("OpenLocalhost"); Add("PhpMyAdmin", "phpMyAdmin"); Add("OpenRoot");
            menu.Items.Add(new ToolStripSeparator());
            Add("StartAll"); Add("StopAll");
            menu.Items.Add(new ToolStripSeparator());
            Add("Show"); Add("Exit");
            theme.ApplyMenu(menu);
            return menu;

            void Add(string name, string label = null) => menu.Items.Add(new ToolStripMenuItem(label ?? text.Get(name),
                null, (_, __) => action(name)) { Name = name });
        }

        internal static void Verify(ContextMenuStrip menu, Localizer text)
        {
            var expected = new[] { "OpenLocalhost", "PhpMyAdmin", "OpenRoot", "StartAll", "StopAll", "Show", "Exit" };
            var actual = menu.Items.OfType<ToolStripMenuItem>().ToArray();
            if (!actual.Select(item => item.Name).SequenceEqual(expected) ||
                actual.Any(item => item.Text != (item.Name == "PhpMyAdmin" ? "phpMyAdmin" : text.Get(item.Name))))
                throw new InvalidDataException("Tray menu does not contain the expected commands and labels.");
            if (StateOf(ServerStatus.Running, ServerStatus.Running) != TrayState.Running ||
                StateOf(ServerStatus.Stopped, ServerStatus.Running) != TrayState.Stopped ||
                StateOf(ServerStatus.Running, ServerStatus.Starting) != TrayState.Transition ||
                StateOf(ServerStatus.Stopping, ServerStatus.Running) != TrayState.Transition ||
                StateOf(ServerStatus.Restarting, ServerStatus.Running) != TrayState.Transition ||
                StateOf(ServerStatus.Running, ServerStatus.Unresponsive) != TrayState.Transition)
                throw new InvalidDataException("Incorrect tray icon state mapping.");
            foreach (var name in new[] { "running", "stopped", "transition" })
                using (ReadIcon(name)) { }
        }

        internal static Icon ReadAppIcon()
        {
            // Load the full ICO; WinForms can select its own large and small frames.
            using (var stream = OpenIcon("app")) return new Icon(stream);
        }

        internal static Icon ReadIcon(string name)
        {
            using (var stream = OpenIcon(name)) return new Icon(stream, SystemInformation.SmallIconSize);
        }

        private static Stream OpenIcon(string name) =>
            typeof(TrayMenu).Assembly.GetManifestResourceStream("SimpleWamp.Artwork." + name + ".ico");

        internal static TrayState StateOf(ServerStatus apache, ServerStatus db) =>
            IsTransition(apache) || IsTransition(db) ? TrayState.Transition :
            apache == ServerStatus.Running && db == ServerStatus.Running ? TrayState.Running : TrayState.Stopped;

        private static bool IsTransition(ServerStatus state) =>
            state == ServerStatus.Starting || state == ServerStatus.Stopping || state == ServerStatus.Restarting ||
            state == ServerStatus.Unresponsive;
    }
}
