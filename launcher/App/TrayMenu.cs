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
                TrayStatus.Map(ServerStatus.Running, ServerStatus.Unresponsive, false, false) != TrayState.Partial)
                throw new InvalidDataException("Incorrect tray icon state mapping.");
            using (var app = BrandIcons.CreateMultiSizeAppIcon())
                foreach (int sz in new[] { 16, 20, 24, 32 })
                    using (var frame = new Icon(app, sz, sz)) VerifyAlpha(frame, sz, requireAppPalette: true);
            foreach (TrayState state in Enum.GetValues(typeof(TrayState)))
            {
                var tip = TrayStatus.FormatTooltip(state, text, state == TrayState.Error ? "Port 8080" : null);
                if (string.IsNullOrWhiteSpace(tip) || tip.Length > TrayStatus.MaxTooltipLength)
                    throw new InvalidDataException("Invalid tray tooltip for state " + state + ": " + tip);
                foreach (int sz in new[] { 16, 20, 24, 32 })
                    using (var frame = BrandIcons.CreateTrayIcon(state, sz)) VerifyAlpha(frame, sz, requireAppPalette: state == TrayState.Idle);
            }
        }

        private static void VerifyAlpha(Icon frame, int size, bool requireAppPalette)
        {
            using (var bitmap = new Bitmap(size, size))
            {
                foreach (var background in new[] { Color.FromArgb(0xF3, 0xF3, 0xF3), Color.FromArgb(0x20, 0x20, 0x20) })
                {
                    using (var graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.Clear(background);
                        graphics.DrawIcon(frame, new Rectangle(0, 0, size, size));
                    }
                    if (bitmap.GetPixel(0, 0) != background || bitmap.GetPixel(size - 1, size - 1) != background ||
                        bitmap.GetPixel(size / 2, size / 5) == background)
                        throw new InvalidDataException("WinForms icon transparency lost during drawing.");
                    if (requireAppPalette && (bitmap.GetPixel(size / 2, size / 5).ToArgb() != unchecked((int)0xFF0099B4) ||
                        bitmap.GetPixel(size / 2, size * 9 / 20).ToArgb() != unchecked((int)0xFF4F8CE4) ||
                        bitmap.GetPixel(size / 2, size * 7 / 10).ToArgb() != unchecked((int)0xFF8B5CF6)))
                        throw new InvalidDataException("Idle tray/app icon does not show the three app colors.");
                }
            }
        }

        internal static Icon ReadAppIcon() => BrandIcons.CreateMultiSizeAppIcon();

        internal static Icon ReadIcon(TrayState state) =>
            BrandIcons.CreateTrayIcon(state, Math.Max(16, SystemInformation.SmallIconSize.Width));
    }
}
