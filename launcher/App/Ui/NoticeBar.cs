using System;
using System.Drawing;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // Non-modal advisory notice strip (replaces modal MessageBox for PHP path / ANSI warnings so Exit/logoff is never blocked).
    internal sealed class NoticeBar : Panel
    {
        private readonly Label messageLabel;
        private readonly FlatButton closeButton;
        private readonly ToolTip tip = new ToolTip { InitialDelay = 200, AutoPopDelay = 12000 };
        private UiTheme theme;
        private double scale = 1.0;
        private Font font;

        internal event Action Dismissed;

        internal NoticeBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Visible = false;
            messageLabel = new Label
            {
                Name = "NoticeMessage",
                AutoSize = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };
            closeButton = new FlatButton
            {
                Name = "DismissNotice",
                Kind = FlatButtonKind.IconOnly,
                Icon = UiIcon.Close,
                DrawText = false
            };
            closeButton.Click += (_, __) => Dismissed?.Invoke();
            Controls.Add(messageLabel);
            Controls.Add(closeButton);
        }

        internal string Message => messageLabel.Text;

        internal int DesiredHeight(double uiScale) => Visible ? DrawHelpers.Px(28, uiScale) : 0;

        internal void ShowMessage(string message, Localizer localizer)
        {
            messageLabel.Text = message ?? string.Empty;
            messageLabel.AccessibleName = message ?? string.Empty;
            tip.SetToolTip(messageLabel, message ?? string.Empty);
            var closeText = localizer?.Get("Dismiss") ?? "Dismiss";
            closeButton.Text = closeButton.AccessibleName = closeText;
            tip.SetToolTip(closeButton, closeText);
            Visible = !string.IsNullOrEmpty(message);
            if (theme != null) LayoutChildren();
            Invalidate();
        }

        internal void ApplyLayout(UiTheme palette, double uiScale)
        {
            theme = palette;
            scale = uiScale;
            BackColor = theme.AmberBg;
            font?.Dispose();
            font = DrawHelpers.MakeFont(11f, scale, FontStyle.Regular);
            messageLabel.Font = font;
            messageLabel.BackColor = theme.AmberBg;
            messageLabel.ForeColor = theme.Amber;
            LayoutChildren();
            Invalidate();
        }

        private void LayoutChildren()
        {
            int padX = DrawHelpers.Px(10, scale);
            int btnSz = DrawHelpers.Px(20, scale);
            closeButton.Bounds = new Rectangle(Math.Max(padX, Width - padX - btnSz), (Height - btnSz) / 2, btnSz, btnSz);
            closeButton.ApplyStyle(theme, scale);
            messageLabel.Bounds = new Rectangle(padX, 0, Math.Max(20, closeButton.Left - padX - DrawHelpers.Px(6, scale)), Height);
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) LayoutChildren();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (theme == null) return;
            using (var pen = new Pen(theme.AmberBorder, 1f))
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                font?.Dispose();
                tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
