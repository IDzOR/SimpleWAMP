using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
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
            if (TrayStatus.Map(ServerStatus.Running, ServerStatus.Running, false, false) != TrayState.Running ||
                TrayStatus.Map(ServerStatus.Stopped, ServerStatus.Running, false, false) != TrayState.Partial ||
                TrayStatus.Map(ServerStatus.Running, ServerStatus.Stopped, false, true) != TrayState.Partial ||
                TrayStatus.Map(ServerStatus.Stopped, ServerStatus.Stopped, true, false) != TrayState.Error ||
                TrayStatus.Map(ServerStatus.Stopped, ServerStatus.Stopped, false, false) != TrayState.Idle ||
                TrayStatus.Map(ServerStatus.Running, ServerStatus.Starting, false, false) != TrayState.Transition ||
                TrayStatus.Map(ServerStatus.Stopping, ServerStatus.Running, false, false) != TrayState.Transition ||
                TrayStatus.Map(ServerStatus.Restarting, ServerStatus.Running, false, false) != TrayState.Transition ||
                TrayStatus.Map(ServerStatus.Running, ServerStatus.Unresponsive, false, false) != TrayState.Transition)
                throw new InvalidDataException("Incorrect tray icon state mapping.");
            using (BrandIcons.CreateMultiSizeAppIcon()) { }
            foreach (TrayState state in Enum.GetValues(typeof(TrayState)))
            {
                var tip = TrayStatus.FormatTooltip(state, text, state == TrayState.Error ? "Port 8080" : null);
                if (string.IsNullOrWhiteSpace(tip) || tip.Length > TrayStatus.MaxTooltipLength)
                    throw new InvalidDataException("Invalid tray tooltip for state " + state + ": " + tip);
                foreach (int sz in new[] { 16, 20, 24, 32 })
                    using (BrandIcons.CreateTrayIcon(state, sz)) { }
            }
        }

        internal static Icon ReadAppIcon() => BrandIcons.CreateMultiSizeAppIcon();

        internal static Icon ReadIcon(TrayState state) =>
            BrandIcons.CreateTrayIcon(state, Math.Max(16, SystemInformation.SmallIconSize.Width));
    }
}
