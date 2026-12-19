using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleWamp.Tests.Tester;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class WindowDragPolicyTests
    {
        // WinForms bases, including controls that a new UI could inherit from or instantiate.
        private static readonly HashSet<string> FrameworkUiTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "Control", "ScrollableControl", "ContainerControl", "Form", "Panel", "Label", "LinkLabel",
            "ButtonBase", "Button", "CheckBox", "RadioButton", "UserControl", "TextBoxBase", "TextBox",
            "RichTextBox", "MaskedTextBox", "ComboBox", "ListControl", "ListBox", "CheckedListBox",
            "ListView", "TreeView", "PictureBox", "TabControl", "TabPage", "GroupBox", "Splitter",
            "SplitContainer", "ToolStrip", "ToolStripDropDown", "ContextMenuStrip", "MenuStrip", "StatusStrip",
            "ToolStripItem", "ToolStripMenuItem", "ToolStripSeparator", "DataGridView", "DateTimePicker",
            "MonthCalendar", "NumericUpDown", "ProgressBar", "TrackBar", "HScrollBar", "VScrollBar",
            "FlowLayoutPanel", "TableLayoutPanel", "WebBrowser", "PropertyGrid", "NotifyIcon"
        };

        private static IEnumerable<string> UiTypes(IEnumerable<string> sources)
        {
            var declarations = new Dictionary<string, (string FullName, string Base)>(StringComparer.Ordinal);
            var constructedFramework = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                var ns = Regex.Match(source, @"(?m)^namespace ([\w.]+)").Groups[1].Value;
                string outer = null;
                foreach (Match match in Regex.Matches(source, @"(?m)^( {4}| {8})(?:\w+[ \t]+)*class[ \t]+(\w+)(?:[ \t]*:[ \t]*([\w.]+))?"))
                {
                    var name = match.Groups[2].Value;
                    if (match.Groups[1].Length == 4) outer = name;
                    var full = ns + "." + (match.Groups[1].Length == 8 ? outer + "+" : "") + name;
                    declarations.Add(name, (full, match.Groups[3].Value.Split('.').Last()));
                }
                foreach (Match match in Regex.Matches(source, @"\bnew[ \t]+(?:System\.Windows\.Forms\.)?(\w+)[ \t]*(?:[({]|$)", RegexOptions.Multiline))
                    if (FrameworkUiTypes.Contains(match.Groups[1].Value)) constructedFramework.Add(match.Groups[1].Value);
            }
            foreach (var (fullName, parent) in declarations.Values)
            {
                string ancestor = parent;
                while (declarations.TryGetValue(ancestor, out var type)) ancestor = type.Base;
                if (FrameworkUiTypes.Contains(ancestor)) yield return fullName;
            }
            foreach (string framework in constructedFramework) yield return "System.Windows.Forms." + framework;
        }

        [Fact]
        public void EveryLauncherUiTypeIsExplicitlyClassified()
        {
            var types = UiTypes(UiRegressionFixtures.AppSources().Select(File.ReadAllText)).ToArray();
            Assert.Contains("SimpleWamp.App.Ui.NavRail+RailStatusIndicator", types);
            Assert.Contains("SimpleWamp.App.Ui.FlatCombo+ComboPopupForm", types);
            Assert.Contains("System.Windows.Forms.TextBox", types);
            Assert.DoesNotContain(types, type => !WindowDragPolicy.IsClassified(type));
        }

        [Fact]
        public void ScannerDoesNotSilentlyAcceptANewInheritedOrFrameworkControl()
        {
            const string sample = "namespace Sample\n{\n    class Parent : Panel { }\n" +
                "    class NewControl : Parent { void Test() { var rich = new RichTextBox(); } }\n}";
            var unknown = UiTypes(new[] { sample }).Where(type => !WindowDragPolicy.IsClassified(type)).ToArray();
            Assert.Contains("Sample.NewControl", unknown);
            Assert.Contains("System.Windows.Forms.RichTextBox", unknown);
        }

        [Theory]
        [InlineData("SimpleWamp.App.MainWindow", true)]
        [InlineData("SimpleWamp.App.LauncherView", true)]
        [InlineData("SimpleWamp.App.Ui.OverviewPage", true)]
        [InlineData("SimpleWamp.App.Ui.ServerCard", true)]
        [InlineData("SimpleWamp.App.Ui.AboutPage", true)]
        [InlineData("SimpleWamp.App.Ui.SettingsPage", true)]
        [InlineData("SimpleWamp.App.Ui.NavRail", true)]
        [InlineData("SimpleWamp.App.Ui.NavRail+RailStatusIndicator", true)]
        [InlineData("SimpleWamp.App.Ui.NoticeBar", true)]
        [InlineData("SimpleWamp.App.Ui.TransientMessage", true)]
        [InlineData("System.Windows.Forms.Panel", true)]
        [InlineData("System.Windows.Forms.Label", true)]
        [InlineData("SimpleWamp.App.Ui.FieldBox", false)]
        [InlineData("System.Windows.Forms.TextBox", false)]
        [InlineData("SimpleWamp.App.Ui.FlatButton", false)]
        [InlineData("SimpleWamp.App.Ui.ToggleSwitch", false)]
        [InlineData("SimpleWamp.App.Ui.FlatCombo", false)]
        [InlineData("SimpleWamp.App.Ui.FlatCombo+ComboPopupForm", false)]
        [InlineData("System.Windows.Forms.LinkLabel", false)]
        [InlineData("System.Windows.Forms.Button", false)]
        [InlineData("System.Windows.Forms.CheckBox", false)]
        [InlineData("System.Windows.Forms.Form", false)]
        [InlineData("System.Windows.Forms.ContextMenuStrip", false)]
        [InlineData("System.Windows.Forms.ToolStripMenuItem", false)]
        [InlineData("System.Windows.Forms.ToolStripSeparator", false)]
        [InlineData("SimpleWamp.App.Ui.FutureSurface", false)]
        [InlineData(null, false)]
        public void OnlyKnownNonInteractiveSurfacesAllowLeftButtonDrag(string type, bool draggable)
        {
            Assert.Equal(draggable, WindowDragPolicy.CanStart(type, leftButton: true));
            Assert.False(WindowDragPolicy.CanStart(type, leftButton: false));
        }
    }
}
