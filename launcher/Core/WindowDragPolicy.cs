using System;
using System.Collections.Generic;

namespace SimpleWamp.Core
{
    public static class WindowDragPolicy
    {
        // Exact types, not base classes: e.g. LinkLabel derives from Label, but is interactive.
        private static readonly HashSet<string> Surfaces = new HashSet<string>(StringComparer.Ordinal)
        {
            "SimpleWamp.App.MainWindow",
            "SimpleWamp.App.LauncherView",
            "SimpleWamp.App.Ui.OverviewPage",
            "SimpleWamp.App.Ui.ServerCard",
            "SimpleWamp.App.Ui.SettingsPage",
            "SimpleWamp.App.Ui.AboutPage",
            "SimpleWamp.App.Ui.PhpPage",
            "SimpleWamp.App.Ui.NavRail",
            "SimpleWamp.App.Ui.NavRail+RailStatusIndicator",
            "SimpleWamp.App.Ui.NoticeBar",
            "SimpleWamp.App.Ui.TransientMessage",
            "System.Windows.Forms.Panel",
            "System.Windows.Forms.Label"
        };

        private static readonly HashSet<string> Interactive = new HashSet<string>(StringComparer.Ordinal)
        {
            "SimpleWamp.App.Ui.FieldBox",
            "SimpleWamp.App.Ui.FlatButton",
            "SimpleWamp.App.Ui.FlatCombo",
            "SimpleWamp.App.Ui.FlatCombo+ComboPopupForm",
            "SimpleWamp.App.Ui.ToggleSwitch",
            "SimpleWamp.App.Ui.PhpTileButton",
            "System.Windows.Forms.Button",
            "System.Windows.Forms.CheckBox",
            "System.Windows.Forms.ContextMenuStrip",
            "System.Windows.Forms.Form",
            "System.Windows.Forms.LinkLabel",
            "System.Windows.Forms.NotifyIcon",
            "System.Windows.Forms.TextBox",
            "System.Windows.Forms.ToolStripMenuItem",
            "System.Windows.Forms.ToolStripSeparator"
        };

        // Unknowns are never draggable; tests flag them so new UI gets an explicit decision.
        public static bool IsClassified(string controlTypeName) =>
            Surfaces.Contains(controlTypeName) ^ Interactive.Contains(controlTypeName);

        public static bool CanStart(string controlTypeName, bool leftButton) =>
            leftButton && Surfaces.Contains(controlTypeName);
    }
}
