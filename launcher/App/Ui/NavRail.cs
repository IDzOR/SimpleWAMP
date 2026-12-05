using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // V2 52px vertical icon rail: Overview, Settings (with amber conflict dot), About.
    internal sealed class NavRail : Panel
    {
        private readonly Dictionary<Page, FlatButton> buttons = new Dictionary<Page, FlatButton>();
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

        internal void ApplyLayout(UiTheme palette, double uiScale)
        {
            theme = palette;
            scale = uiScale;
            BackColor = theme.Bar;
            int btnSz = DrawHelpers.Px(36, scale);
            int gap = DrawHelpers.Px(6, scale);
            int top = DrawHelpers.Px(8, scale);
            int x = (Width - btnSz) / 2;
            int index = 0;
            foreach (Page page in new[] { Page.General, Page.Settings, Page.About })
            {
                var b = buttons[page];
                b.Bounds = new Rectangle(x, top + index * (btnSz + gap), btnSz, btnSz);
                b.ApplyStyle(theme, scale);
                index++;
            }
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
    }
}
