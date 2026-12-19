using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    internal static class WindowDrag
    {
        private const int WmNcLButtonDown = 0x00A1;
        private const int HtCaption = 2;

        internal static void Attach(Form window)
        {
            AttachTree(window);

            void AttachTree(Control control)
            {
                control.ControlAdded += OnAdded;
                control.ControlRemoved += OnRemoved;
                if (WindowDragPolicy.CanStart(control.GetType().FullName, leftButton: true))
                    control.MouseDown += OnMouseDown;
                foreach (Control child in control.Controls) AttachTree(child);
            }

            void OnAdded(object sender, ControlEventArgs e) => AttachTree(e.Control);
            void OnRemoved(object sender, ControlEventArgs e) => DetachTree(e.Control);

            void DetachTree(Control control)
            {
                control.ControlAdded -= OnAdded;
                control.ControlRemoved -= OnRemoved;
                control.MouseDown -= OnMouseDown;
                foreach (Control child in control.Controls) DetachTree(child);
            }

            void OnMouseDown(object sender, MouseEventArgs e)
            {
                var surface = (Control)sender;
                // A disabled child can send its click to the parent instead. Still treat it
                // as the hit target; disabled inputs/buttons are not caption surfaces.
                var child = surface.GetChildAtPoint(e.Location, GetChildAtPointSkip.Invisible);
                if (!WindowDragPolicy.CanStart((child ?? surface).GetType().FullName, e.Button == MouseButtons.Left)) return;
                ReleaseCapture();
                SendMessage(window.Handle, WmNcLButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
    }
}
