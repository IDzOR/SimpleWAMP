using System;

namespace SimpleWamp.Core
{
    public readonly struct PixelRect
    {
        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }
        public int Right => X + Width;
        public int Bottom => Y + Height;

        public PixelRect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }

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

        public const int BaseClientLogicalWidth = 520;
        // Includes >=8 logical px safety margin above Settings content (265 + 20 strip = 285)
        // so cumulative Math.Round steps never clip at fractional Windows DPIs (96..288).
        public const int BaseClientLogicalHeight = 296;
        public const int TransientMessageLogicalHeight = 20;
        public const int NoticeBarLogicalHeight = 28;

        // Returns the required client logical height so showing NoticeBar expands the window
        // instead of shrinking the page viewport and clipping the page contents.
        public static int ComputeRequiredClientLogicalHeight(bool noticeVisible)
        {
            return BaseClientLogicalHeight + (noticeVisible ? NoticeBarLogicalHeight : 0);
        }

        public static int ComputePageViewportHeight(int clientHeightPx, double scale, bool noticeVisible)
        {
            int messageH = UiScale.Pixels(TransientMessageLogicalHeight, scale);
            int noticeH = noticeVisible ? UiScale.Pixels(NoticeBarLogicalHeight, scale) : 0;
            return Math.Max(0, clientHeightPx - messageH - noticeH);
        }

        // Exact vertical content bottoms (in scaled px) matching SettingsPage, OverviewPage and AboutPage.
        public static int ComputeSettingsContentBottom(double scale)
        {
            int padY = UiScale.Pixels(10, scale);
            int gap = UiScale.Pixels(8, scale);
            int cardPadY = UiScale.Pixels(7, scale);
            int labH = UiScale.Pixels(16, scale);
            int ctlH = UiScale.Pixels(26, scale);
            int rowGap = UiScale.Pixels(5, scale);
            int smallCardH = cardPadY + labH + UiScale.Pixels(3, scale) + ctlH + rowGap + ctlH + cardPadY;
            int rootCardH = cardPadY + labH + UiScale.Pixels(3, scale) + ctlH + cardPadY;
            return padY + smallCardH + gap + smallCardH + gap + rootCardH;
        }

        public static int ComputeOverviewContentBottom(double scale, int conflictCardCount)
        {
            int conflicts = Math.Max(0, Math.Min(2, conflictCardCount));
            int padY = UiScale.Pixels(10, scale);
            int gap = UiScale.Pixels(8, scale);
            int card1 = UiScale.Pixels(conflicts >= 1 ? 74 : 54, scale);
            int card2 = UiScale.Pixels(conflicts >= 2 ? 74 : 54, scale);
            return padY + card1 + gap + card2 + UiScale.Pixels(12, scale) + UiScale.Pixels(18, scale) + UiScale.Pixels(56, scale);
        }

        public static int ComputeAboutContentBottom(double scale, int componentCount)
        {
            int padY = UiScale.Pixels(10, scale);
            int gap = UiScale.Pixels(8, scale);
            int idH = UiScale.Pixels(68, scale);
            int compH = UiScale.Pixels(8, scale) + Math.Max(1, componentCount) * UiScale.Pixels(26, scale);
            int btnH = UiScale.Pixels(26, scale);
            return padY + idH + gap + compH + gap + btnH;
        }

        // Actual rendered bottom of AboutPage's footer row, which aligns to the bottom of the page viewport when extra space exists.
        public static int ComputeAboutRenderedContentBottom(double scale, int componentCount, int viewportHeightPx)
        {
            int padY = UiScale.Pixels(10, scale);
            int gap = UiScale.Pixels(8, scale);
            int idH = UiScale.Pixels(68, scale);
            int compH = UiScale.Pixels(8, scale) + Math.Max(1, componentCount) * UiScale.Pixels(26, scale);
            int btnH = UiScale.Pixels(26, scale);
            int compBottom = padY + idH + gap + compH;
            int footY = Math.Max(compBottom + gap, viewportHeightPx - padY - btnH);
            return footY + btnH;
        }

        // Vertically centers the transient status message inside the free strip between contentBottomPx
        // and (clientHeightPx - noticeHeightPx). Falls back to bottom-aligned if the strip is shorter than messageHeightPx.
        public static PixelRect ComputeTransientMessageBounds(
            int railWidthPx, int contentWidthPx, int clientHeightPx, int noticeHeightPx, int contentBottomPx, int messageHeightPx)
        {
            int safeRail = Math.Max(0, railWidthPx);
            int safeContentW = Math.Max(0, contentWidthPx);
            int safeNotice = Math.Max(0, noticeHeightPx);
            int stripBottom = Math.Max(0, clientHeightPx - safeNotice);
            int safeMsgH = Math.Max(0, Math.Min(messageHeightPx, stripBottom));
            int stripTop = Math.Max(0, Math.Min(contentBottomPx, stripBottom));
            int stripH = stripBottom - stripTop;
            int y = stripH >= safeMsgH
                ? stripTop + (stripH - safeMsgH) / 2
                : Math.Max(0, stripBottom - safeMsgH);
            return new PixelRect(safeRail, y, safeContentW, safeMsgH);
        }

        public static bool IsVerticallyClipped(int contentBottom, int viewportHeight)
        {
            return contentBottom > Math.Max(0, viewportHeight);
        }

        public static string FormatVerticalClipMessage(string element, int contentBottom, int viewportHeight)
        {
            return "Text overflow: " + (element ?? "unknown") + " vertical clip (bottom " +
                contentBottom + "px > viewport " + viewportHeight + "px)";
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
