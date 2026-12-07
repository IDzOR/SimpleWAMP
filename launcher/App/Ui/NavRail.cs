using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 52px vertical icon rail: Overview, Settings (with amber conflict dot), About, plus bottom service status icons.
    internal sealed class NavRail : Panel
    {
        private readonly Dictionary<Page, FlatButton> buttons = new Dictionary<Page, FlatButton>();
        private readonly RailStatusIndicator[] statusIcons;
        private readonly ToolTip tip = new ToolTip { InitialDelay = 250, ReshowDelay = 100, AutoPopDelay = 5000 };
        private UiTheme theme;
        private double scale = 1.0;
        private Page current = Page.General;

        internal event Action<Page> PageSelected;

        internal NavRail()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AddItem(Page.General, UiIcon.Overview);
            AddItem(Page.Settings, UiIcon.Cog);
            AddItem(Page.About, UiIcon.Info);
            statusIcons = new[]
            {
                new RailStatusIndicator(UiIcon.Feather) { Name = "RailStatusApache" },
                new RailStatusIndicator(UiIcon.Database) { Name = "RailStatusMariaDb" }
            };
            Controls.Add(statusIcons[0]);
            Controls.Add(statusIcons[1]);
        }

        private void AddItem(Page page, UiIcon icon)
        {
            var button = new FlatButton
            {
                Kind = FlatButtonKind.IconOnly,
                Icon = icon,
                DrawText = false,
                Name = "Nav" + page
            };
            button.Click += (_, __) => PageSelected?.Invoke(page);
            buttons[page] = button;
            Controls.Add(button);
        }

        internal void ApplyText(Localizer text)
        {
            SetCaption(Page.General, text.Get("Overview"));
            SetCaption(Page.Settings, text.Get("Settings"));
            SetCaption(Page.About, text.Get("About"));
        }

        private void SetCaption(Page page, string label)
        {
            var b = buttons[page];
            b.Text = label;
            b.AccessibleName = label;
            tip.SetToolTip(b, label);
        }

        internal void SetActivePage(Page page)
        {
            current = page;
            foreach (var pair in buttons)
            {
                pair.Value.Active = pair.Key == current;
                pair.Value.Invalidate();
            }
        }

        internal void SetConflictBadge(bool hasConflict)
        {
            var settingsBtn = buttons[Page.Settings];
            if (settingsBtn.ShowAmberBadge != hasConflict)
            {
                settingsBtn.ShowAmberBadge = hasConflict;
                settingsBtn.Invalidate();
            }
        }

        internal void SetServiceStatus(int index, RailIconState state, string accessibleName)
        {
            if (index < 0 || index >= statusIcons.Length) return;
            statusIcons[index].UpdateState(state, accessibleName);
        }

        internal void ApplyLayout(UiTheme palette, double uiScale)
        {
            theme = palette;
            scale = uiScale;
            BackColor = theme.Bar;
            int btnSz = DrawHelpers.Px(UiLayout.RailButtonSizeLogical, scale);
            int gap = DrawHelpers.Px(UiLayout.RailButtonGapLogical, scale);
            int top = DrawHelpers.Px(UiLayout.RailTopPadLogical, scale);
            int x = (Width - btnSz) / 2;
            int index = 0;
            foreach (Page page in new[] { Page.General, Page.Settings, Page.About })
            {
                var b = buttons[page];
                b.Bounds = new Rectangle(x, top + index * (btnSz + gap), btnSz, btnSz);
                b.ApplyStyle(theme, scale);
                index++;
            }
            int iconSz = DrawHelpers.Px(UiLayout.RailIconSizeLogical, scale);
            int iconGap = DrawHelpers.Px(UiLayout.RailIconGapLogical, scale);
            int bottomPad = DrawHelpers.Px(UiLayout.RailBottomPadLogical, scale);
            int ix = Math.Max(0, (Width - 1 - iconSz) / 2);
            int dbY = Math.Max(top + 3 * (btnSz + gap), Height - bottomPad - iconSz);
            int apacheY = Math.Max(top + 3 * (btnSz + gap), dbY - iconGap - iconSz);
            statusIcons[0].Bounds = new Rectangle(ix, apacheY, iconSz, iconSz);
            statusIcons[1].Bounds = new Rectangle(ix, dbY, iconSz, iconSz);
            statusIcons[0].ApplyStyle(theme, scale);
            statusIcons[1].ApplyStyle(theme, scale);
            Invalidate();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (theme != null) ApplyLayout(theme, scale);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (theme == null) return;
            using (var pen = new Pen(theme.Border, 1f))
                e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }

        // Non-interactive, non-focusable, hit-test-transparent status icon (color only; no hover/focus/click/tab stop).
        private sealed class RailStatusIndicator : Control
        {
            private const int WsExTransparent = 0x00000020;
            private const int WmNcHitTest = 0x0084;
            private const int HtTransparent = -1;

            private readonly UiIcon icon;
            private UiTheme theme;
            private RailIconState state = RailIconState.Stopped;

            internal RailStatusIndicator(UiIcon icon)
            {
                this.icon = icon;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                Cursor = Cursors.Default;
                AccessibleRole = AccessibleRole.Graphic;
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= WsExTransparent;
                    return cp;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmNcHitTest)
                {
                    m.Result = (IntPtr)HtTransparent;
                    return;
                }
                base.WndProc(ref m);
            }

            internal void ApplyStyle(UiTheme palette, double uiScale)
            {
                if (ReferenceEquals(theme, palette)) return;
                theme = palette;
                BackColor = theme.Bar;
                Invalidate();
            }

            internal void UpdateState(RailIconState nextState, string accessibleName)
            {
                bool changed = state != nextState;
                state = nextState;
                if (!string.Equals(AccessibleName, accessibleName, StringComparison.Ordinal))
                    AccessibleName = accessibleName;
                if (changed) Invalidate();
            }

            protected override void OnPaintBackground(PaintEventArgs e) { }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (theme == null) { base.OnPaintBackground(e); return; }
                using (var bg = new SolidBrush(theme.Bar))
                    e.Graphics.FillRectangle(bg, ClientRectangle);
                Color color = RailStatus.ColorRgb(state) is int rgb
                    ? Color.FromArgb(unchecked((int)0xFF000000) | rgb)
                    : theme.Gray;
                SvgIcons.Draw(e.Graphics, icon, new RectangleF(0, 0, Width, Height), color, strokeInViewBox: 1.85f);
            }
        }
    }
}
