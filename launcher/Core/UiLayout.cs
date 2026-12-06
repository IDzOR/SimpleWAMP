using System;

namespace SimpleWamp.Core
{
    // Pure layout geometry helpers shared by WinForms views and verified by headless unit tests.
    public static class UiLayout
    {
        // Computes the label column width inside a card from measured text width + gap.
        // Preserves full label visibility by shrinking the companion field down to minFieldWidth
        // (and further to at most 1/3 of the card if the card is extremely narrow).
        public static int ComputeLabelColumnWidth(int cardInnerWidth, int maxMeasuredLabelWidth, int labelGap, int minFieldWidth)
        {
            int safeInner = Math.Max(0, cardInnerWidth);
            int safeLabel = Math.Max(0, maxMeasuredLabelWidth);
            int safeGap = Math.Max(0, labelGap);
            int safeMinField = Math.Max(0, minFieldWidth);
            int desired = safeLabel + safeGap;
            int maxAllowed = Math.Max(0, safeInner - safeMinField);
            if (desired <= maxAllowed) return desired;

            int hardMinField = Math.Min(safeMinField, safeInner / 3);
            return Math.Min(desired, Math.Max(0, safeInner - hardMinField));
        }

        // Splits Settings 2-column width using the V2 1:1.3 ratio, shifting only when a column needs more width.
        public static void SplitSettingsColumns(int innerWidth, int gap, int leftMinWidth, int rightMinWidth, out int leftWidth, out int rightWidth)
        {
            int available = Math.Max(0, innerWidth - Math.Max(0, gap));
            int left = (int)Math.Round(available / 2.3);
            int right = available - left;
            int safeLeftMin = Math.Max(0, leftMinWidth);
            int safeRightMin = Math.Max(0, rightMinWidth);

            if (left < safeLeftMin)
            {
                int maxLeft = Math.Max(left, available - safeRightMin);
                left = Math.Min(safeLeftMin, maxLeft);
                right = available - left;
            }
            else if (right < safeRightMin)
            {
                int maxRight = Math.Max(right, available - safeLeftMin);
                right = Math.Min(safeRightMin, maxRight);
                left = available - right;
            }

            leftWidth = Math.Max(0, left);
            rightWidth = Math.Max(0, right);
        }

        // Computes a button width wide enough for its measured label + horizontal padding.
        public static int ComputeButtonWidth(int preferredWidth, int measuredTextWidth, int horizontalPadding, int maxWidth)
        {
            int needed = Math.Max(Math.Max(0, preferredWidth), Math.Max(0, measuredTextWidth) + Math.Max(0, horizontalPadding));
            return maxWidth > 0 ? Math.Min(needed, maxWidth) : needed;
        }

        public static bool IsTextOverflowing(int measuredWidth, int availableWidth)
        {
            return measuredWidth > Math.Max(0, availableWidth);
        }

        public static string FormatOverflowMessage(string element, string text, int measuredWidth, int availableWidth)
        {
            return "Text overflow: " + (element ?? "unknown") + " '" + (text ?? string.Empty) + "' (measured " +
                measuredWidth + "px > rect " + availableWidth + "px)";
        }
    }
}
