using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // Measures rendered labels against their actual draw rectangles to catch clipped text in CI.
    internal static class UiOverflowCheck
    {
        internal const TextFormatFlags SingleLineFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        internal const TextFormatFlags TightFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        internal static int MeasureWidth(string text, Font font, bool noPadding = false)
        {
            if (string.IsNullOrEmpty(text) || font == null) return 0;
            var flags = noPadding ? TightFlags : SingleLineFlags;
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), flags).Width;
        }

        internal static void Check(List<string> overflows, string element, string text, Font font, int availableWidth, bool noPadding = false)
        {
            if (overflows == null || string.IsNullOrEmpty(text) || font == null) return;
            int measured = MeasureWidth(text, font, noPadding);
            if (UiLayout.IsTextOverflowing(measured, availableWidth))
                overflows.Add(UiLayout.FormatOverflowMessage(element, text, measured, availableWidth));
        }
    }
}
