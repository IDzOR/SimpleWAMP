using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 horizontal server row card: icon bubble, title/port (or amber conflict line), status pill, action button.
    internal sealed class ServerCard : Panel
    {
        private readonly UiIcon serviceIcon;
        private readonly string serviceName;
        private readonly string restartLabelKey;
        private readonly FlatButton actionButton;
        private readonly FlatButton restartButton;
        private readonly ToolTip tip = new ToolTip { InitialDelay = 250, AutoPopDelay = 6000 };
        private UiTheme theme;
        private double scale = 1.0;
        private Font nameFont, subFont, pillFont;
        private Localizer text;
        private ServerStatus status = ServerStatus.Stopped;
        private bool canStop, enabled = true;
        private int port;
        private string conflictMessage;

        internal event Action PrimaryActionClicked;
        internal event Action ChangePortClicked;
        internal event Action RestartClicked;

        internal ServerCard(ServerKind kind, UiIcon icon, bool supportsRestart)
        {
            serviceName = ServerCardLogic.ServiceName(kind);
            restartLabelKey = ServerCardLogic.RestartLabelKey(kind);
            serviceIcon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            actionButton = new FlatButton { Name = serviceName + "Action", AccessibleDescription = serviceName };
            actionButton.Click += (_, __) =>
            {
                if (HasConflict) ChangePortClicked?.Invoke();
                else PrimaryActionClicked?.Invoke();
            };
            Controls.Add(actionButton);

            if (supportsRestart)
            {
                restartButton = new FlatButton
                {
                    Name = "Restart" + serviceName,
                    Kind = FlatButtonKind.Default,
                    Icon = UiIcon.Restart,
                    DrawText = false,
                    Visible = false
                };
                restartButton.Click += (_, __) => RestartClicked?.Invoke();
                Controls.Add(restartButton);
            }
        }

        internal string Extra { get; set; } // Shown after the port.
        private string PortText => text.Format("PortLabel", port.ToString(CultureInfo.InvariantCulture)) + (Extra == null ? string.Empty : " · " + Extra);

        internal bool HasConflict => !string.IsNullOrEmpty(conflictMessage) && status == ServerStatus.Stopped;

        internal int DesiredHeight(double uiScale) => DrawHelpers.Px(HasConflict ? UiLayout.ServerCardConflictHeightLogical : UiLayout.ServerCardRowHeightLogical, uiScale);

        internal void UpdateState(ServerStatus nextStatus, bool nextCanStop, bool nextEnabled, int nextPort, string nextConflict, Localizer localizer)
        {
            bool conflictChanged = HasConflict != (!string.IsNullOrEmpty(nextConflict) && nextStatus == ServerStatus.Stopped);
            status = nextStatus;
            canStop = nextCanStop;
            enabled = nextEnabled;
            port = nextPort;
            conflictMessage = nextConflict;
            text = localizer;
            SyncButtons();
            if (conflictChanged && theme != null) LayoutChildren();
            Invalidate();
        }

        internal void ApplyLayout(UiTheme palette, double uiScale, Localizer localizer)
        {
            theme = palette;
            scale = uiScale;
            text = localizer;
            BackColor = HasConflict ? theme.AmberBg : theme.Card;
            UiFonts.ReplaceOwned(ref nameFont, 13f, scale, FontStyle.Bold);
            UiFonts.ReplaceOwned(ref subFont, 11f, scale, FontStyle.Regular);
            UiFonts.ReplaceOwned(ref pillFont, 11f, scale, FontStyle.Bold);
            SyncButtons();
            LayoutChildren();
            Invalidate();
        }

        private void SyncButtons()
        {
            if (text == null) return;
            if (HasConflict)
            {
                actionButton.Kind = FlatButtonKind.Outline;
                actionButton.Text = text.Get("ChangePort");
                actionButton.AccessibleName = serviceName + " - " + actionButton.Text;
                actionButton.Enabled = enabled;
                tip.SetToolTip(this, conflictMessage);
            }
            else if (status == ServerStatus.Starting || status == ServerStatus.Stopping || status == ServerStatus.Restarting)
            {
                actionButton.Kind = FlatButtonKind.Default;
                actionButton.Text = text.Get(status.ToString());
                actionButton.AccessibleName = serviceName + " - " + actionButton.Text;
                actionButton.Enabled = false;
                tip.SetToolTip(this, string.Empty);
            }
            else if (canStop)
            {
                actionButton.Kind = FlatButtonKind.Default;
                actionButton.Text = text.Get("Stop");
                actionButton.AccessibleName = serviceName + " - " + actionButton.Text;
                actionButton.Enabled = enabled;
                tip.SetToolTip(this, string.Empty);
            }
            else
            {
                actionButton.Kind = FlatButtonKind.Primary;
                actionButton.Text = text.Get("Start");
                actionButton.AccessibleName = serviceName + " - " + actionButton.Text;
                actionButton.Enabled = enabled;
                tip.SetToolTip(this, string.Empty);
            }

            if (restartButton != null)
            {
                bool showRestart = ServerCardLogic.CanShowRestartButton(true, status, HasConflict);
                restartButton.Visible = showRestart;
                restartButton.Enabled = ServerCardLogic.CanEnableRestartButton(true, status, HasConflict, enabled);
                var label = text.Get(restartLabelKey);
                restartButton.Text = label;
                restartButton.AccessibleName = label;
                tip.SetToolTip(restartButton, label);
            }

            BackColor = theme == null ? BackColor : (HasConflict ? theme.AmberBg : theme.Card);
            if (theme != null)
            {
                actionButton.ApplyStyle(theme, scale);
                restartButton?.ApplyStyle(theme, scale);
            }
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) LayoutChildren();
        }

        private void LayoutChildren()
        {
            int padX = DrawHelpers.Px(UiLayout.CardPadXLogical, scale);
            int rowH = DrawHelpers.Px(UiLayout.ServerCardRowHeightLogical, scale);
            int btnH = DrawHelpers.Px(26, scale);
            int baseBtnW = DrawHelpers.Px(HasConflict ? 98 : 80, scale);
            int btnW = UiLayout.ComputeButtonWidth(baseBtnW, actionButton.MeasureTextWidth(), DrawHelpers.Px(18, scale), Math.Max(baseBtnW, Width / 2));
            int btnY = (rowH - btnH) / 2;
            int actionX = Width - padX - btnW;
            actionButton.Bounds = new Rectangle(Math.Max(padX, actionX), btnY, btnW, btnH);

            if (restartButton != null)
            {
                int rSz = btnH;
                int rX = actionX - DrawHelpers.Px(6, scale) - rSz;
                restartButton.Bounds = new Rectangle(Math.Max(padX, rX), btnY, rSz, rSz);
            }
        }

        internal void CollectTextOverflows(System.Collections.Generic.List<string> overflows)
        {
            if (theme == null || text == null || nameFont == null) return;
            int padX = DrawHelpers.Px(UiLayout.CardPadXLogical, scale);
            int bubSz = DrawHelpers.Px(28, scale);
            string pillText = HasConflict ? text.Get("PortInUse") : text.Get(status.ToString());
            int rightAnchor = (restartButton != null && restartButton.Visible ? restartButton.Left : actionButton.Left) - DrawHelpers.Px(8, scale);
            int pillW = DrawHelpers.MeasurePillWidth(pillText, pillFont, scale);
            int pillX = Math.Max(padX + bubSz + DrawHelpers.Px(80, scale), rightAnchor - pillW);
            int actualPillW = Math.Min(pillW, Math.Max(0, rightAnchor - pillX));
            UiOverflowCheck.Check(overflows, "ServerCard." + serviceName + ".Pill", pillText, pillFont, DrawHelpers.PillTextAvailableWidth(actualPillW, scale), noPadding: true);

            int textX = padX + bubSz + DrawHelpers.Px(10, scale);
            int textW = Math.Max(20, pillX - textX - DrawHelpers.Px(6, scale));
            UiOverflowCheck.Check(overflows, "ServerCard." + serviceName + ".Title", serviceName, nameFont, textW, noPadding: false);
            if (!HasConflict)
            {
                string portText = PortText;
                UiOverflowCheck.Check(overflows, "ServerCard." + serviceName + ".Port", portText, subFont, textW, noPadding: false);
            }
            if (restartButton != null && restartButton.Visible)
            {
                if (pillX + actualPillW > restartButton.Left)
                    overflows.Add("Text overflow: ServerCard." + serviceName + ".Pill overlaps Restart button");
                if (restartButton.Right > actionButton.Left)
                    overflows.Add("Text overflow: ServerCard." + serviceName + ".Restart overlaps Action button");
            }
            else if (pillX + actualPillW > actionButton.Left)
            {
                overflows.Add("Text overflow: ServerCard." + serviceName + ".Pill overlaps Action button");
            }
            actionButton.CollectTextOverflows(overflows, "ServerCard." + serviceName + ".Action");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (theme == null || text == null || nameFont == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var parentBg = Parent?.BackColor ?? theme.Page;
            using (var bg = new SolidBrush(parentBg))
                g.FillRectangle(bg, ClientRectangle);

            float radius = DrawHelpers.Px(8, scale);
            Color fill = HasConflict ? theme.AmberBg : theme.Card;
            Color border = HasConflict ? theme.AmberBorder : theme.Border;
            DrawHelpers.FillAndDrawRounded(g, new RectangleF(0, 0, Width, Height), radius, fill, border, Math.Max(1f, (float)Math.Round(scale)));

            int padX = DrawHelpers.Px(UiLayout.CardPadXLogical, scale);
            int rowH = DrawHelpers.Px(UiLayout.ServerCardRowHeightLogical, scale);
            int bubSz = DrawHelpers.Px(28, scale);
            int bubY = (rowH - bubSz) / 2;
            var bubRect = new RectangleF(padX, bubY, bubSz, bubSz);
            DrawHelpers.FillRounded(g, bubRect, DrawHelpers.Px(8, scale), HasConflict ? theme.AmberBg : theme.AccentSoft);
            int icoSz = DrawHelpers.Px(17, scale);
            SvgIcons.Draw(g, serviceIcon, new RectangleF(bubRect.X + (bubSz - icoSz) / 2f, bubRect.Y + (bubSz - icoSz) / 2f, icoSz, icoSz),
                HasConflict ? theme.Amber : theme.AccentText);

            // Status pill sits left of the button(s).
            string pillText = HasConflict ? text.Get("PortInUse") : text.Get(status.ToString());
            Color pillBg, pillFg;
            if (HasConflict || status == ServerStatus.Starting || status == ServerStatus.Stopping || status == ServerStatus.Restarting || status == ServerStatus.Unresponsive)
            {
                pillBg = theme.AmberBg;
                pillFg = theme.Amber;
            }
            else if (status == ServerStatus.Running)
            {
                pillBg = theme.GreenBg;
                pillFg = theme.Green;
            }
            else
            {
                pillBg = theme.GrayBg;
                pillFg = theme.Gray;
            }
            int rightAnchor = (restartButton != null && restartButton.Visible ? restartButton.Left : actionButton.Left) - DrawHelpers.Px(8, scale);
            int pillH = DrawHelpers.Px(20, scale);
            int pillW = DrawHelpers.MeasurePillWidth(pillText, pillFont, scale);
            int pillX = Math.Max(padX + bubSz + DrawHelpers.Px(80, scale), rightAnchor - pillW);
            var pillRect = new Rectangle(pillX, (rowH - pillH) / 2, Math.Min(pillW, Math.Max(0, rightAnchor - pillX)), pillH);
            if (pillRect.Width > 10)
                DrawHelpers.DrawPill(g, pillRect, pillBg, pillFg, pillText, pillFont, scale);

            // Service name + port subtitle.
            int textX = padX + bubSz + DrawHelpers.Px(10, scale);
            int textW = Math.Max(20, pillRect.X - textX - DrawHelpers.Px(6, scale));
            if (HasConflict)
            {
                var titleRect = new Rectangle(textX, 0, textW, rowH);
                TextRenderer.DrawText(g, serviceName, nameFont, titleRect, theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                var confRect = new Rectangle(textX, rowH - DrawHelpers.Px(4, scale), Math.Max(20, Width - textX - padX), Height - rowH + DrawHelpers.Px(2, scale));
                TextRenderer.DrawText(g, conflictMessage, subFont, confRect, theme.Amber,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                int nameH = DrawHelpers.Px(18, scale);
                int subH = DrawHelpers.Px(15, scale);
                int topY = (rowH - (nameH + subH)) / 2;
                TextRenderer.DrawText(g, serviceName, nameFont, new Rectangle(textX, topY, textW, nameH), theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                string portText = PortText;
                TextRenderer.DrawText(g, portText, subFont, new Rectangle(textX, topY + nameH, textW, subH), theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                UiFonts.DisposeOwned(ref nameFont);
                UiFonts.DisposeOwned(ref subFont);
                UiFonts.DisposeOwned(ref pillFont);
                tip.Dispose();
            }
        }
    }
}
