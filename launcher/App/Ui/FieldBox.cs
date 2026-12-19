using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // Rounded-border host around a native WinForms TextBox (preserves native editing, clipboard, IME, WM_SETTEXT).
    internal sealed class FieldBox : Control
    {
        private UiTheme theme;
        private double scale = 1.0;
        private Font font;
        private Color? backdrop;
        private FieldState state = FieldState.Normal;

        internal TextBox Input { get; }
        internal event Action<bool> CommitRequested;

        internal FieldBox(bool revertInvalidOnLostFocus = true)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Input = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Margin = Padding.Empty
            };
            Input.GotFocus += (_, __) => Invalidate();
            Input.LostFocus += (_, __) =>
            {
                Invalidate();
                // Leave handles normal navigation; LostFocus also covers leaving the window itself.
                if (revertInvalidOnLostFocus && state == FieldState.Invalid) CommitRequested?.Invoke(true);
            };
            Input.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    CommitRequested?.Invoke(false);
                }
            };
            Input.Leave += (_, __) => CommitRequested?.Invoke(true);
            Controls.Add(Input);
            Click += (_, __) => Input.Focus();
        }

        internal FieldState State
        {
            get => state;
            set { if (state != value) { state = value; Invalidate(); } }
        }

        internal string Value
        {
            get => Input.Text;
            set => Input.Text = value ?? string.Empty;
        }

        internal void FocusAndSelect()
        {
            Input.Focus();
            Input.SelectAll();
        }

        internal void ApplyStyle(UiTheme palette, double uiScale, Color? backdrop = null)
        {
            theme = palette;
            this.backdrop = backdrop;
            scale = uiScale;
            UiFonts.Replace(ref font, Input, 12f, scale, FontStyle.Regular);
            Input.BackColor = theme.Field;
            Input.ForeColor = theme.Text;
            LayoutInput();
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutInput();
        }

        private void LayoutInput()
        {
            int padX = DrawHelpers.Px(8, scale);
            int inputH = Input.PreferredHeight;
            int y = Math.Max(2, (Height - inputH) / 2);
            Input.Bounds = new Rectangle(padX, y, Math.Max(10, Width - padX * 2), inputH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (theme == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var parentBg = backdrop ?? Parent?.BackColor ?? theme.Card;
            using (var bg = new SolidBrush(parentBg))
                g.FillRectangle(bg, ClientRectangle);

            float radius = DrawHelpers.Px(6, scale);
            Color border = state == FieldState.Invalid ? theme.Red
                : state == FieldState.Busy ? theme.AmberBorder
                : state == FieldState.Valid ? theme.Green
                : Input.Focused ? theme.Accent
                : theme.ControlBorder;
            float bw = (state == FieldState.Invalid || state == FieldState.Busy || Input.Focused) ? Math.Max(1.5f, (float)(1.5 * scale)) : Math.Max(1f, (float)Math.Round(scale));
            DrawHelpers.FillAndDrawRounded(g, new RectangleF(0, 0, Width, Height), radius, theme.Field, border, bw);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) UiFonts.DisposeOwned(ref font);
        }
    }
}
