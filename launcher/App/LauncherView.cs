using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal enum Page { General, Settings, About }

    internal sealed class LauncherView : TableLayoutPanel
    {
        private enum Style { Sidebar, Card, Muted, Navigation, Primary }
        private static readonly string[] ThemeValues = { "system", "light", "dark" };
        private readonly double scale;
        private readonly string folder;
        private readonly Localizer text;
        private readonly Action<string> action;
        private readonly Font normal, heading, brand;
        private readonly Dictionary<Page, Panel> pages = new Dictionary<Page, Panel>();
        private readonly Dictionary<Page, Button> navigation = new Dictionary<Page, Button>();
        private readonly Button[] serverButtons = new Button[2];
        private readonly Label[] serverState = new Label[2];
        private readonly Panel[] serverLights = new Panel[2];
        private readonly ServerStatus[] states = new ServerStatus[2];
        private readonly TextBox apachePort = new TextBox(), databasePort = new TextBox(), root = new TextBox { ReadOnly = true };
        private readonly ComboBox language = new ComboBox(), theme = new ComboBox();
        private readonly List<string> languages = new List<string> { "en", "cs" };
        private readonly CheckBox browser, minimized, closeToTray, autoStart;
        private readonly Button save;
        private Button restartApache;
        private readonly Label saved;
        private UiTheme palette;
        internal Page CurrentPage { get; private set; }

        internal LauncherView(string folder, LauncherSettings settings, Localizer text, UiTheme palette,
            Action<string> action, Icon appIcon, double previewScale, double deviceScale)
        {
            this.folder = folder;
            this.text = text;
            this.action = action;
            scale = previewScale == 0 ? deviceScale : previewScale;
            normal = UiFont(10, FontStyle.Regular);
            heading = UiFont(20, FontStyle.Bold);
            brand = UiFont(13, FontStyle.Bold);

            Font UiFont(float points, FontStyle style) => previewScale == 0 ? new Font("Segoe UI", points, style) :
                new Font("Segoe UI", (float)(points * 96 / 72 * previewScale), style, GraphicsUnit.Pixel);
            Font = normal;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            ColumnCount = 2;
            RowCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(144)));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var sidebar = Grid(1, 7);
            sidebar.Tag = Style.Sidebar;
            sidebar.Padding = Pad(12, 14, 12, 10);
            const int logoRowHeight = 38;
            Row(sidebar, logoRowHeight); Row(sidebar, 22); Row(sidebar, 18);
            foreach (Page page in Enum.GetValues(typeof(Page))) Row(sidebar, 42);
            sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var logo = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            logo.SizeChanged += (_, __) => logo.Invalidate();
            logo.Paint += (_, e) =>
            {
                // The row height already includes WinForms scaling, a rebuild, or the preview scale.
                var logoScale = (double)logo.ClientSize.Height / logoRowHeight;
                int size = (int)Math.Round(32 * logoScale);
                if (size <= 0) return;
                // Actual frames in app.ico: choose the smallest one that will not be upscaled.
                int frame = size <= 32 ? 32 : size <= 40 ? 40 : size <= 48 ? 48 : size <= 64 ? 64 : 256;
                using (var icon = new Icon(appIcon, frame, frame))
                    e.Graphics.DrawIcon(icon, new Rectangle((int)Math.Round(8 * logoScale), (int)Math.Round(logoScale), size, size));
            };
            sidebar.Controls.Add(logo, 0, 0);
            var identity = Caption("SimpleWAMP");
            identity.Font = brand;
            identity.Margin = Pad(6, 0, 0, 0);
            sidebar.Controls.Add(identity, 0, 1);
            foreach (Page page in Enum.GetValues(typeof(Page)))
            {
                var nav = ButtonFor(text.Get(page.ToString()), () => ShowPage(page), Style.Navigation);
                nav.TextAlign = ContentAlignment.MiddleLeft;
                nav.Padding = Pad(8, 0, 0, 0);
                nav.Margin = Pad(0, 2, 0, 3);
                navigation.Add(page, nav);
                sidebar.Controls.Add(nav, 0, (int)page + 3);
            }
            Controls.Add(sidebar, 0, 0);

            var host = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            Controls.Add(host, 1, 0);
            foreach (Page page in Enum.GetValues(typeof(Page)))
            {
                var panel = new Panel { AutoScroll = true, Dock = DockStyle.Fill, Margin = Padding.Empty, Visible = false };
                pages.Add(page, panel);
                host.Controls.Add(panel);
            }
            AddGeneral();
            var fields = PageGrid(Page.Settings, 4);
            var form = Grid(2, 5);
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(142)));
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++) Row(form, i == 2 ? 40 : 35);
            apachePort.Text = settings.ApachePort.ToString(CultureInfo.InvariantCulture);
            databasePort.Text = settings.MariaDbPort.ToString(CultureInfo.InvariantCulture);
            apachePort.MaxLength = databasePort.MaxLength = 5;
            apachePort.Width = databasePort.Width = Px(102);
            AddField("ApachePort", apachePort, 0);
            AddField("MySqlPort", databasePort, 1);
            root.Text = settings.RootDirectory;
            var picker = Grid(2, 1);
            picker.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(108)));
            root.Dock = DockStyle.Fill;
            root.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            picker.Controls.Add(root, 0, 0);
            var browse = ButtonFor(text.Get("Browse"), Browse);
            browse.Margin = Pad(4, 3, 0, 3);
            picker.Controls.Add(browse, 1, 0);
            AddField("DocumentRoot", picker, 2);
            language.Items.AddRange(new object[] { "English", "Čeština" });
            if (!languages.Contains(settings.Language))
            {
                languages.Add(settings.Language);
                language.Items.Add(settings.Language);
            }
            language.SelectedIndex = languages.IndexOf(settings.Language);
            theme.Items.AddRange(new object[] { text.Get("SystemTheme"), text.Get("LightTheme"), text.Get("DarkTheme") });
            theme.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeValues, settings.Theme));
            ConfigureCombo(language);
            ConfigureCombo(theme);
            AddField("Language", language, 3);
            AddField("Theme", theme, 4);
            fields.Controls.Add(form, 0, 1);
            browser = Check("OpenBrowser", settings.OpenBrowser);
            minimized = Check("StartMinimized", settings.StartMinimized);
            closeToTray = Check("CloseToTray", settings.CloseToTray);
            autoStart = Check("AutoStart", settings.AutoStart);
            var options = Grid(1, 4);
            var switches = new[] { browser, minimized, closeToTray, autoStart };
            for (int i = 0; i < switches.Length; i++)
            {
                Row(options, 27);
                options.Controls.Add(switches[i], 0, i);
            }
            fields.Controls.Add(options, 0, 2);
            var footer = Grid(2, 1);
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(110)));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            save = ButtonFor(text.Get("Save"), () => action("Save"), Style.Primary);
            saved = Caption(string.Empty, Style.Muted);
            saved.Margin = Pad(12, 0, 0, 0);
            footer.Controls.Add(save, 0, 0);
            footer.Controls.Add(saved, 1, 0);
            fields.Controls.Add(footer, 0, 3);
            Row(fields, 180); Row(fields, 118); Row(fields, 42);
            AddAbout();
            ApplyTheme(palette);
            ShowPage(Page.General);

            void AddField(string key, Control editor, int row)
            {
                var label = Caption(text.Get(key));
                form.Controls.Add(label, 0, row);
                editor.AccessibleName = label.Text;
                if (!(editor is TableLayoutPanel)) editor.Anchor = AnchorStyles.Left;
                form.Controls.Add(editor, 1, row);
            }
        }

        internal void ShowPage(Page page)
        {
            CurrentPage = page;
            foreach (var entry in pages) entry.Value.Visible = entry.Key == page;
            foreach (var entry in navigation) ColorButton(entry.Value, entry.Key == page);
        }

        internal bool TryReadSettings(out LauncherSettings result, out string error)
        {
            result = null;
            var key = LauncherSettings.ValidatePorts(apachePort.Text, databasePort.Text, out int a, out int b);
            string storedRoot = null;
            if (key == null && !Configuration.TryStoreExistingRoot(folder, root.Text, out storedRoot)) key = "InvalidRoot";
            error = key == null ? null : text.Get(key);
            if (error != null) return false;
            result = new LauncherSettings
            {
                ApachePort = a, MariaDbPort = b, RootDirectory = storedRoot,
                Language = languages[language.SelectedIndex], Theme = ThemeValues[theme.SelectedIndex],
                OpenBrowser = browser.Checked, StartMinimized = minimized.Checked, CloseToTray = closeToTray.Checked, AutoStart = autoStart.Checked
            };
            return true;
        }

        internal void ShowStoredRoot(string stored) => root.Text = stored;
        internal void SetBusy(bool busy) => save.Enabled = !busy;
        internal void ShowSaved() => saved.Text = text.Get("SettingsSaved");
        internal void ClearSaved() => saved.Text = string.Empty;

        internal void SetServer(int index, ServerStatus state, bool canStop, bool enabled)
        {
            if (states[index] != state)
            {
                states[index] = state;
                serverLights[index].Invalidate();
            }
            serverState[index].Text = text.Get(state.ToString());
            serverButtons[index].Text = text.Get(canStop ? "Stop" : "Start");
            serverButtons[index].Enabled = enabled;
            if (index == 0) restartApache.Enabled = enabled && state == ServerStatus.Running;
        }

        internal void ApplyTheme(UiTheme themeChoice)
        {
            palette = themeChoice;
            Visit(this, palette.Background);
            foreach (var entry in navigation) ColorButton(entry.Value, entry.Key == CurrentPage);
            foreach (var light in serverLights) light.Invalidate();

            void Visit(Control control, Color inherited)
            {
                control.ForeColor = control.Tag is Style s && s == Style.Muted ? palette.Muted : palette.Text;
                control.BackColor = control.Tag is Style role && role == Style.Sidebar ? palette.Sidebar :
                    (control.Tag is Style card && card == Style.Card) || control is TextBox || control is ComboBox ? palette.Surface : inherited;
                if (control is Button button) ColorButton(button, false);
                if (control is LinkLabel link)
                {
                    link.LinkColor = palette.Accent;
                    link.ActiveLinkColor = palette.Accent;
                    link.VisitedLinkColor = palette.Accent;
                }
                foreach (Control child in control.Controls) Visit(child, control.BackColor);
            }
        }

        private void AddGeneral()
        {
            var content = PageGrid(Page.General, 6);
            Row(content, 64); Row(content, 64); Row(content, 16); Row(content, 100); Row(content, 40);
            for (int i = 0; i < serverButtons.Length; i++)
            {
                var index = i;
                var card = Grid(4, 1);
                card.Tag = Style.Card;
                card.Padding = Pad(12, 4, 9, 4);
                card.Margin = Pad(0, 4, 0, 4);
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(23)));
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(100)));
                var light = new Panel { Width = Px(13), Height = Px(13), Anchor = AnchorStyles.Left, Margin = Padding.Empty };
                light.Paint += (_, e) =>
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    var state = states[index];
                    using (var fill = new SolidBrush(state == ServerStatus.Running ? palette.Green :
                        state == ServerStatus.Stopped ? palette.Red : palette.Amber))
                        e.Graphics.FillEllipse(fill, 1, 1, light.ClientSize.Width - 2, light.ClientSize.Height - 2);
                };
                var name = index == 0 ? "Apache" : "MySQL";
                var label = Caption(name);
                var status = Caption(string.Empty, Style.Muted);
                var button = ButtonFor(text.Get("Start"), () => action(index == 0 ? "ToggleApache" : "ToggleDb"));
                button.AccessibleDescription = name;
                button.Margin = Pad(0, 4, 0, 4);
                card.Controls.Add(light, 0, 0);
                card.Controls.Add(label, 1, 0);
                card.Controls.Add(status, 2, 0);
                card.Controls.Add(button, 3, 0);
                serverLights[i] = light;
                serverState[i] = status;
                serverButtons[i] = button;
                content.Controls.Add(card, 0, i + 1);
            }
            var quick = Grid(2, 2);
            quick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            quick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            Row(quick, 46); Row(quick, 46);
            AddShortcut("OpenLocalhost", text.Get("OpenLocalhost"), 0, 0);
            AddShortcut("PhpMyAdmin", "phpMyAdmin", 1, 0);
            AddShortcut("OpenRoot", text.Get("OpenRoot"), 0, 1);
            AddShortcut("Logs", text.Get("Logs") + " ▾", 1, 1);
            content.Controls.Add(quick, 0, 4);
            restartApache = ButtonFor(text.Get("RestartApache"), () => action("RestartApache"));
            restartApache.Dock = DockStyle.None;
            restartApache.Anchor = AnchorStyles.Left;
            restartApache.AutoSize = true;
            restartApache.Padding = Pad(7, 0, 7, 0);
            content.Controls.Add(restartApache, 0, 5);

            void AddShortcut(string key, string label, int column, int row)
            {
                var button = ButtonFor(label, () => action(key));
                button.Name = key;
                button.Margin = column == 0 ? Pad(0, 3, 5, 3) : Pad(5, 3, 0, 3);
                quick.Controls.Add(button, column, row);
            }
        }

        private void AddAbout()
        {
            var content = PageGrid(Page.About, 5);
            Row(content, 32); Row(content, 154); Row(content, 32); Row(content, 32);
            content.Controls.Add(Caption(text.Format("LauncherVersion", typeof(LauncherView).Assembly.GetName().Version)), 0, 1);
            var versions = Grid(2, 5);
            versions.Tag = Style.Card;
            versions.Padding = Pad(12, 4, 12, 4);
            versions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
            versions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49));
            int row = 0;
            foreach (var component in PackageVersions.Read(folder))
            {
                Row(versions, 28);
                versions.Controls.Add(Caption(component.Key), 0, row);
                versions.Controls.Add(Caption(component.Value ?? text.Get("UnknownVersion"), Style.Muted), 1, row++);
            }
            content.Controls.Add(versions, 0, 2);
            var link = new LinkLabel { AutoSize = true, Text = "GitHub · IDzOR/SimpleWAMP", Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            link.LinkClicked += (_, __) => action("GitHub");
            content.Controls.Add(link, 0, 3);
            content.Controls.Add(Caption(text.Get("License"), Style.Muted), 0, 4);
        }

        private TableLayoutPanel PageGrid(Page page, int rows)
        {
            var panel = Grid(1, rows);
            panel.Dock = DockStyle.Top;
            panel.AutoSize = true;
            panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            panel.Padding = Pad(20, 12, 20, 14);
            var title = Caption(text.Get(page.ToString()));
            title.Font = heading;
            Row(panel, 52);
            panel.Controls.Add(title, 0, 0);
            pages[page].Controls.Add(panel);
            return panel;
        }

        private void Browse()
        {
            using (var picker = new FolderBrowserDialog
            {
                Description = text.Get("DocumentRoot"),
                SelectedPath = Configuration.ResolveRoot(folder, root.Text)
            })
                if (picker.ShowDialog(FindForm()) == DialogResult.OK)
                    root.Text = Configuration.StoreRoot(folder, picker.SelectedPath);
        }

        private void ConfigureCombo(ComboBox box)
        {
            box.Width = Px(176);
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.FlatStyle = FlatStyle.Flat;
            box.DrawMode = DrawMode.OwnerDrawFixed;
            box.ItemHeight = Px(19);
            box.DrawItem += (_, e) =>
            {
                if (e.Index < 0) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                using (var brush = new SolidBrush(selected ? palette.Selected : palette.Surface))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), box.Font, e.Bounds, palette.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
        }

        private void ColorButton(Button button, bool selected)
        {
            var role = button.Tag is Style style ? style : (Style?)null;
            button.UseVisualStyleBackColor = false;
            button.FlatAppearance.BorderColor = palette.Border;
            button.FlatAppearance.BorderSize = role == Style.Navigation ? 0 : 1;
            button.BackColor = selected ? palette.Selected : role == Style.Navigation ? palette.Sidebar :
                role == Style.Primary ? palette.Primary : palette.Surface;
            button.ForeColor = role == Style.Primary ? palette.PrimaryText : palette.Text;
            if (role != Style.Primary)
            {
                button.FlatAppearance.MouseOverBackColor = palette.Selected;
                button.FlatAppearance.MouseDownBackColor = palette.Selected;
            }
        }

        private Button ButtonFor(string label, Action click, Style? style = null)
        {
            var button = new Button { Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Text = label, Tag = style, Margin = Pad(0, 3, 0, 3) };
            button.Click += (_, __) => click();
            return button;
        }

        private CheckBox Check(string key, bool value) => new CheckBox
        {
            AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty, Checked = value, Text = text.Get(key)
        };

        private Label Caption(string value, Style? style = null) => new Label
        {
            Text = value, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty, Tag = style
        };

        private TableLayoutPanel Grid(int cols, int rows) => new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = cols, RowCount = rows
        };

        private int Px(int units) => (int)Math.Round(units * scale);
        private Padding Pad(int left, int top, int right, int bottom) => new Padding(Px(left), Px(top), Px(right), Px(bottom));
        private void Row(TableLayoutPanel panel, int height) => panel.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(height)));

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            normal.Dispose();
            heading.Dispose();
            brand.Dispose();
        }
    }
}
