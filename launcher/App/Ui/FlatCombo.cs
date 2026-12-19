using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // Fully owner-painted dropdown select with an instant, non-animated borderless popup
    // (replaces the native ComboBox list that Windows slide-animates white before owner-draw).
    internal sealed class FlatCombo : Control
    {
        private const int CbSetCurSel = 0x014E;
        private const int CbShowDropDown = 0x014F;

        private readonly ItemCollection items;
        private readonly Stopwatch typeaheadClock = Stopwatch.StartNew();
        private TimeSpan lastTypeahead = TimeSpan.MinValue;
        private string typeaheadBuffer = string.Empty;
        private UiTheme theme;
        private double scale = 1.0;
        private Font font;
        private Color? backdrop;
        private bool hovered;
        private int selectedIndex = -1;
        private int itemHeight = 20;
        private ComboPopupForm popup;
        private OutsideClickFilter clickFilter;
        private Form attachedOwner;

        internal event EventHandler SelectedIndexChanged;
        internal ItemCollection Items => items;
        internal bool IsPopupOpen => popup != null && !popup.IsDisposed && popup.Visible;

        internal int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                int clamped = value >= 0 && value < items.Count ? value : -1;
                if (selectedIndex == clamped) return;
                selectedIndex = clamped;
                SyncText();
                Invalidate(ClientRectangle);
                if (IsPopupOpen) popup.Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        internal string SelectedText => selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : string.Empty;

        internal FlatCombo()
        {
            items = new ItemCollection(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.ComboBox;
        }

        internal void ApplyStyle(UiTheme palette, double uiScale, Color? backdrop = null)
        {
            if (ReferenceEquals(theme, palette) && scale == uiScale && this.backdrop == backdrop) return;
            theme = palette;
            this.backdrop = backdrop;
            scale = uiScale;
            UiFonts.Replace(ref font, this, 12f, scale, FontStyle.Regular);
            int nextItemHeight = Math.Max(16, DrawHelpers.Px(22, scale));
            if (itemHeight != nextItemHeight) itemHeight = nextItemHeight;
            if (IsPopupOpen) popup.ApplyStyleAndResize();
            Invalidate(ClientRectangle);
        }

        internal int ChromeWidth(double uiScale) =>
            DrawHelpers.Px(8, uiScale) + DrawHelpers.Px(14, uiScale) + DrawHelpers.Px(6, uiScale) + DrawHelpers.Px(4, uiScale);

        internal int MeasureMinWidth(double uiScale)
        {
            var activeFont = font ?? Font;
            int maxText = 0;
            for (int i = 0; i < items.Count; i++)
                maxText = Math.Max(maxText, UiOverflowCheck.MeasureWidth(items[i], activeFont, noPadding: false));
            return maxText + ChromeWidth(uiScale);
        }

        internal void CollectTextOverflows(List<string> overflows, string elementName)
        {
            var activeFont = font ?? Font;
            if (activeFont == null) return;
            int chevSz = DrawHelpers.Px(14, scale);
            int chevX = Width - chevSz - DrawHelpers.Px(6, scale);
            int textAvail = Math.Max(0, chevX - DrawHelpers.Px(10, scale));
            for (int i = 0; i < items.Count; i++)
                UiOverflowCheck.Check(overflows, elementName + "[" + i + "]", items[i], activeFont, textAvail, noPadding: false);
        }

        internal void OpenPopup()
        {
            if (!Enabled || !Visible || theme == null || items.Count == 0 || !IsHandleCreated) return;
            if (IsPopupOpen) return;
            if (popup == null || popup.IsDisposed) popup = new ComboPopupForm(this);
            popup.HoverIndex = selectedIndex >= 0 ? selectedIndex : 0;
            popup.OpenAtCombo();
            AttachDismissHooks();
            Invalidate(ClientRectangle);
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        }

        internal void ClosePopup()
        {
            bool wasOpen = IsPopupOpen;
            DetachDismissHooks();
            if (popup != null && !popup.IsDisposed && popup.Visible) popup.HideImmediate();
            if (!wasOpen) return;
            Invalidate(ClientRectangle);
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        }

        internal void CommitFromPopup(int index)
        {
            ClosePopup();
            if (index >= 0 && index < items.Count) SelectedIndex = index;
        }

        private void AttachDismissHooks()
        {
            if (clickFilter == null)
            {
                clickFilter = new OutsideClickFilter(this);
                Application.AddMessageFilter(clickFilter);
            }
            var form = FindForm();
            if (form != null && !ReferenceEquals(attachedOwner, form))
            {
                attachedOwner = form;
                attachedOwner.Deactivate += OnOwnerDismiss;
                attachedOwner.Move += OnOwnerDismiss;
                attachedOwner.Resize += OnOwnerDismiss;
                attachedOwner.VisibleChanged += OnOwnerDismiss;
            }
        }

        private void DetachDismissHooks()
        {
            if (clickFilter != null)
            {
                Application.RemoveMessageFilter(clickFilter);
                clickFilter = null;
            }
            if (attachedOwner != null)
            {
                attachedOwner.Deactivate -= OnOwnerDismiss;
                attachedOwner.Move -= OnOwnerDismiss;
                attachedOwner.Resize -= OnOwnerDismiss;
                attachedOwner.VisibleChanged -= OnOwnerDismiss;
                attachedOwner = null;
            }
        }

        private void OnOwnerDismiss(object sender, EventArgs e) => ClosePopup();

        private void SyncText()
        {
            string next = SelectedText;
            if (!string.Equals(base.Text, next, StringComparison.Ordinal)) base.Text = next;
        }

        private void OnItemsCleared()
        {
            ClosePopup();
            selectedIndex = -1;
            SyncText();
            Invalidate(ClientRectangle);
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new FlatComboAccessibleObject(this);

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            if (key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End ||
                key == Keys.PageUp || key == Keys.PageDown)
                return true;
            if (IsPopupOpen && (key == Keys.Escape || key == Keys.Return || key == Keys.Space))
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            if (!Focused) Focus();
            if (IsPopupOpen) ClosePopup();
            else OpenPopup();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Enabled || items.Count == 0) return;
            if (IsPopupOpen)
            {
                popup.HoverIndex = ComboPopupLogic.NavigateWheel(popup.HoverIndex, items.Count, e.Delta);
                popup.Invalidate();
            }
            else
            {
                SelectedIndex = ComboPopupLogic.NavigateWheel(selectedIndex, items.Count, e.Delta);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled || items.Count == 0) return;
            if (e.KeyCode == Keys.F4 || (e.Alt && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)))
            {
                if (IsPopupOpen) ClosePopup();
                else OpenPopup();
                e.Handled = true;
                return;
            }
            if (IsPopupOpen)
            {
                if (e.KeyCode == Keys.Escape) { ClosePopup(); e.Handled = true; return; }
                if (e.KeyCode == Keys.Return || e.KeyCode == Keys.Space) { CommitFromPopup(popup.HoverIndex); e.Handled = true; return; }
                if (TryMapNavKey(e.KeyCode, out var nav))
                {
                    popup.HoverIndex = ComboPopupLogic.Navigate(popup.HoverIndex, items.Count, nav);
                    popup.Invalidate();
                    e.Handled = true;
                }
                return;
            }
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Return)
            {
                OpenPopup();
                e.Handled = true;
                return;
            }
            if (TryMapNavKey(e.KeyCode, out var closedNav))
            {
                SelectedIndex = ComboPopupLogic.Navigate(selectedIndex, items.Count, closedNav);
                e.Handled = true;
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!Enabled || items.Count == 0 || char.IsControl(e.KeyChar)) return;
            var now = typeaheadClock.Elapsed;
            var elapsed = lastTypeahead == TimeSpan.MinValue ? TimeSpan.MaxValue : now - lastTypeahead;
            lastTypeahead = now;
            typeaheadBuffer = ComboPopupLogic.UpdateTypeaheadBuffer(typeaheadBuffer, elapsed, e.KeyChar, ComboPopupLogic.DefaultTypeaheadResetWindow);
            int current = IsPopupOpen ? popup.HoverIndex : selectedIndex;
            int match = ComboPopupLogic.FindTypeaheadMatch(items.BackingList, current, typeaheadBuffer);
            if (match >= 0)
            {
                if (IsPopupOpen) { popup.HoverIndex = match; popup.Invalidate(); }
                else SelectedIndex = match;
                e.Handled = true;
            }
        }

        private static bool TryMapNavKey(Keys key, out ComboNavKey nav)
        {
            switch (key)
            {
                case Keys.Up: nav = ComboNavKey.Up; return true;
                case Keys.Down: nav = ComboNavKey.Down; return true;
                case Keys.Home: nav = ComboNavKey.Home; return true;
                case Keys.End: nav = ComboNavKey.End; return true;
                case Keys.PageUp: nav = ComboNavKey.PageUp; return true;
                case Keys.PageDown: nav = ComboNavKey.PageDown; return true;
                default: nav = ComboNavKey.Down; return false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == CbSetCurSel)
            {
                int next = unchecked((int)m.WParam.ToInt64());
                if (next >= 0 && next < items.Count)
                {
                    SelectedIndex = next;
                    m.Result = (IntPtr)next;
                }
                else m.Result = (IntPtr)(-1);
                return;
            }
            if (m.Msg == CbShowDropDown)
            {
                if (m.WParam != IntPtr.Zero) OpenPopup();
                else ClosePopup();
                m.Result = IsPopupOpen ? popup.Handle : IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHover(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(false); }
        private void SetHover(bool value)
        {
            if (hovered == value) return;
            hovered = value;
            Invalidate(ClientRectangle);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(ClientRectangle); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); ClosePopup(); Invalidate(ClientRectangle); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); if (!Enabled) ClosePopup(); Invalidate(ClientRectangle); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) ClosePopup(); }
        protected override void OnHandleDestroyed(EventArgs e) { DetachDismissHooks(); base.OnHandleDestroyed(e); }
        protected override void OnPaintBackground(PaintEventArgs e) { } // OnPaint covers the entire client rect.

        protected override void OnPaint(PaintEventArgs e)
        {
            if (theme == null) { base.OnPaintBackground(e); return; }
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var parentBg = backdrop ?? Parent?.BackColor ?? theme.Card;
            float radius = DrawHelpers.Px(6, scale);
            using (var bg = new SolidBrush(parentBg))
                g.FillRectangle(bg, ClientRectangle);
            bool active = Focused || IsPopupOpen;
            Color border = active ? theme.Accent : theme.ControlBorder;
            float bw = active ? Math.Max(1.5f, (float)(1.5 * scale)) : Math.Max(1f, (float)Math.Round(scale));
            DrawHelpers.FillAndDrawRounded(g, new RectangleF(0, 0, Width, Height), radius, Enabled && hovered ? theme.Hover : theme.Field, border, bw);

            int chevSz = DrawHelpers.Px(14, scale);
            int chevX = Width - chevSz - DrawHelpers.Px(6, scale);
            SvgIcons.Draw(g, UiIcon.ChevronDown, new RectangleF(chevX, (Height - chevSz) / 2f, chevSz, chevSz), theme.Muted);

            if (selectedIndex >= 0 && selectedIndex < items.Count)
            {
                var textRect = new Rectangle(DrawHelpers.Px(8, scale), 0, Math.Max(0, chevX - DrawHelpers.Px(10, scale)), Height);
                TextRenderer.DrawText(g, items[selectedIndex], font ?? Font, textRect, Enabled ? theme.Text : theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DetachDismissHooks();
                if (popup != null && !popup.IsDisposed) popup.Dispose();
                popup = null;
                UiFonts.DisposeOwned(ref font);
            }
            base.Dispose(disposing);
        }

        internal sealed class ItemCollection
        {
            private readonly FlatCombo owner;
            private readonly List<string> list = new List<string>();
            internal ItemCollection(FlatCombo owner) => this.owner = owner;
            internal IReadOnlyList<string> BackingList => list;
            internal int Count => list.Count;
            internal string this[int index] => list[index];
            internal void Add(string text) => list.Add(text ?? string.Empty);
            internal void Clear() { list.Clear(); owner.OnItemsCleared(); }
        }

        private sealed class FlatComboAccessibleObject : ControlAccessibleObject
        {
            private readonly FlatCombo owner;
            internal FlatComboAccessibleObject(FlatCombo owner) : base(owner) => this.owner = owner;
            public override AccessibleRole Role => AccessibleRole.ComboBox;
            public override string Value => owner.SelectedText;
            public override AccessibleStates State =>
                base.State | (owner.IsPopupOpen ? AccessibleStates.Expanded : AccessibleStates.Collapsed);
            public override void DoDefaultAction()
            {
                if (owner.IsPopupOpen) owner.ClosePopup();
                else owner.OpenPopup();
            }
        }

        private sealed class OutsideClickFilter : IMessageFilter
        {
            private const int WmLButtonDown = 0x0201;
            private const int WmRButtonDown = 0x0204;
            private const int WmMButtonDown = 0x0207;
            private const int WmNcLButtonDown = 0x00A1;
            private const int WmNcRButtonDown = 0x00A4;
            private readonly FlatCombo owner;

            internal OutsideClickFilter(FlatCombo owner) => this.owner = owner;

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WmLButtonDown && m.Msg != WmRButtonDown && m.Msg != WmMButtonDown &&
                    m.Msg != WmNcLButtonDown && m.Msg != WmNcRButtonDown)
                    return false;
                if (!owner.IsPopupOpen)
                {
                    owner.DetachDismissHooks();
                    return false;
                }
                IntPtr target = m.HWnd;
                if (target == owner.Handle || target == owner.popup.Handle) return false;
                owner.ClosePopup();
                return false;
            }
        }

        // Instant, non-animated borderless popup form: WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, no WS_EX_LAYERED, no CS_DROPSHADOW.
        private sealed class ComboPopupForm : Form
        {
            private const int WsExNoActivate = 0x08000000;
            private const int WsExToolWindow = 0x00000080;
            private const int WsExLayered = 0x00080000;
            private const int CsDropShadow = 0x00020000;
            private const int WmEraseBkgnd = 0x0014;
            private const int WmMouseActivate = 0x0021;
            private const int WmDpiChanged = 0x02E0;
            private const int MaNoActivate = 3;
            private const int SwHide = 0;
            private const uint SwpNoActivate = 0x0010;
            private const uint SwpShowWindow = 0x0040;

            private readonly FlatCombo owner;
            internal int HoverIndex = -1;

            internal ComboPopupForm(FlatCombo owner)
            {
                this.owner = owner;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= WsExNoActivate | WsExToolWindow;
                    cp.ExStyle &= ~WsExLayered;
                    cp.ClassStyle &= ~CsDropShadow;
                    return cp;
                }
            }

            internal void OpenAtCombo()
            {
                var parentForm = owner.FindForm();
                if (parentForm != null && !ReferenceEquals(Owner, parentForm)) Owner = parentForm;
                ApplyStyleAndResize();
                if (!Visible) Show();
                SetWindowPos(Handle, IntPtr.Zero, Left, Top, Width, Height, SwpNoActivate | SwpShowWindow);
                Invalidate();
                Update();
            }

            internal void HideImmediate()
            {
                if (IsHandleCreated) ShowWindow(Handle, SwHide);
                if (Visible) Hide();
            }

            internal void ApplyStyleAndResize()
            {
                if (owner.theme == null) return;
                BackColor = owner.theme.Field;
                int padY = DrawHelpers.Px(4, owner.scale);
                int borderPx = Math.Max(1, (int)Math.Round(owner.scale));
                int popupH = ComboPopupLogic.ComputePopupHeight(owner.items.Count, owner.itemHeight, padY, borderPx);
                var screenPt = owner.PointToScreen(Point.Empty);
                var work = Screen.FromControl(owner).WorkingArea;
                var place = ComboPopupLogic.ComputePlacement(
                    screenPt.X, screenPt.Y, owner.Width, owner.Height, popupH,
                    work.Left, work.Top, work.Right, work.Bottom, DrawHelpers.Px(2, owner.scale));
                Bounds = new Rectangle(place.X, place.Y, place.Width, place.Height);
                UpdateRoundedRegion();
                Invalidate();
            }

            private void UpdateRoundedRegion()
            {
                float radius = DrawHelpers.Px(6, owner.scale);
                using (var path = DrawHelpers.RoundedRect(new RectangleF(0, 0, Width, Height), radius))
                {
                    var previous = Region;
                    Region = new Region(path);
                    previous?.Dispose();
                }
            }

            protected override void OnDpiChanged(DpiChangedEventArgs e)
            {
                // Popup bounds and region are computed from owner.scale; prevent WinForms auto-rescale.
                e.Cancel = true;
            }

            protected override void OnVisibleChanged(EventArgs e)
            {
                base.OnVisibleChanged(e);
                if (!Visible) owner.DetachDismissHooks();
            }

            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                owner.DetachDismissHooks();
                base.OnFormClosed(e);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) owner.DetachDismissHooks();
                base.Dispose(disposing);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmDpiChanged)
                {
                    m.Result = IntPtr.Zero;
                    return;
                }
                if (m.Msg == WmEraseBkgnd)
                {
                    m.Result = (IntPtr)1;
                    return;
                }
                if (m.Msg == WmMouseActivate)
                {
                    m.Result = (IntPtr)MaNoActivate;
                    return;
                }
                base.WndProc(ref m);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int padY = DrawHelpers.Px(4, owner.scale);
                int borderPx = Math.Max(1, (int)Math.Round(owner.scale));
                int next = ComboPopupLogic.HitTestItem(e.Y, owner.items.Count, owner.itemHeight, padY, borderPx);
                if (next != HoverIndex)
                {
                    HoverIndex = next;
                    Invalidate();
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                int padY = DrawHelpers.Px(4, owner.scale);
                int borderPx = Math.Max(1, (int)Math.Round(owner.scale));
                int hit = ComboPopupLogic.HitTestItem(e.Y, owner.items.Count, owner.itemHeight, padY, borderPx);
                if (hit >= 0) owner.CommitFromPopup(hit);
                else owner.ClosePopup();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (owner.items.Count == 0) return;
                HoverIndex = ComboPopupLogic.NavigateWheel(HoverIndex, owner.items.Count, e.Delta);
                Invalidate();
            }

            protected override void OnPaintBackground(PaintEventArgs e) { }

            protected override void OnPaint(PaintEventArgs e)
            {
                var theme = owner.theme;
                if (theme == null) return;
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float radius = DrawHelpers.Px(6, owner.scale);
                float bw = Math.Max(1f, (float)Math.Round(owner.scale));
                using (var bg = new SolidBrush(theme.Field))
                    g.FillRectangle(bg, ClientRectangle);
                DrawHelpers.FillAndDrawRounded(g, new RectangleF(0, 0, Width, Height), radius, theme.Field, theme.ControlBorder, bw);

                int padY = DrawHelpers.Px(4, owner.scale);
                int borderPx = Math.Max(1, (int)Math.Round(owner.scale));
                int rowInsetX = DrawHelpers.Px(3, owner.scale) + borderPx;
                int textPadX = DrawHelpers.Px(8, owner.scale);
                int checkSz = DrawHelpers.Px(12, owner.scale);
                int rowH = owner.itemHeight;
                float rowRadius = DrawHelpers.Px(4, owner.scale);
                var activeFont = owner.font ?? owner.Font;

                for (int i = 0; i < owner.items.Count; i++)
                {
                    int y = borderPx + padY + i * rowH;
                    var rowRect = new Rectangle(rowInsetX, y, Math.Max(0, Width - rowInsetX * 2), rowH);
                    if (i == HoverIndex)
                        DrawHelpers.FillRounded(g, rowRect, rowRadius, theme.Hover);
                    int rightReserved = checkSz + DrawHelpers.Px(8, owner.scale);
                    var textRect = new Rectangle(rowRect.X + textPadX, rowRect.Y,
                        Math.Max(0, rowRect.Width - textPadX - rightReserved), rowRect.Height);
                    TextRenderer.DrawText(g, owner.items[i], activeFont, textRect, theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    if (i == owner.selectedIndex)
                    {
                        var checkRect = new RectangleF(rowRect.Right - checkSz - DrawHelpers.Px(6, owner.scale),
                            rowRect.Y + (rowRect.Height - checkSz) / 2f, checkSz, checkSz);
                        SvgIcons.Draw(g, UiIcon.Check, checkRect, theme.AccentText, strokeInViewBox: 2.0f);
                    }
                }
            }

            [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmdShow);
            [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
        }
    }
}
