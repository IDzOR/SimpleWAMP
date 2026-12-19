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

        // Tightened layout constants (~15% smaller paddings/gaps; fonts, control heights, hit targets >= 28px and rail icons unchanged).
        public const int PagePadXLogical = 10;                 // was 12 (-16.7%)
        public const int PagePadYLogical = 9;                  // was 10 (-10.0%)
        public const int SectionGapLogical = 7;                // was 8 (-12.5%, >= 4px)
        public const int CardPadXLogical = 9;                  // was 10 (-10.0%)
        public const int CardPadYLogical = 6;                  // was 7 (-14.3%)
        public const int SettingsHeadingGapLogical = 3;        // was 3 (0%; 2.55 rounds to 3)
        public const int SettingsPortHeightLogical = 28;
        public const int SettingsPortConfirmGapLogical = 4;
        public const int SettingsPortBottomPadLogical = 5;
        public const int SettingsRowGapLogical = 4;            // was 5 (-20.0%, >= 4px)
        public const int SettingsLabelGapLogical = 9;          // was 10 (-10.0%)
        public const int OverviewQuickLabelGapLogical = 10;    // was 12 (-16.7%)
        public const int OverviewQuickLabelHeightLogical = 17; // was 18 (-5.6%; 16px label + 1px gap)
        public const int ServerCardRowHeightLogical = 51;      // was 54 (-14.3% inner vertical padding)
        public const int ServerCardConflictHeightLogical = 71; // was 74 (51 + 20)
        public const int AboutIdCardHeightLogical = 65;        // was 68 (-13.6% inner vertical padding)
        public const int AboutIdCardPadXLogical = 12;          // was 14 (-14.3%)
        public const int AboutCompCardPadYHalfLogical = 3;     // was 4 (-25.0%)
        public const int AboutCompCardPadYLogical = 6;         // was 8 (2 * 3 symmetric)
        public const int AboutCompCardPadXLogical = 10;        // was 12 (-16.7%)
        public const int RailLogicalWidth = 48;                // was 52 (34 + 2*7; side pad 8->7, -12.5%)
        public const int RailButtonSizeLogical = 34;           // was 36 (hit target >= 28px preserved)
        public const int RailTopPadLogical = 7;                // was 8 (-12.5%)
        public const int RailButtonGapLogical = 5;             // was 6 (-16.7%)
        public const int RailIconSizeLogical = 16;             // unchanged
        public const int RailIconGapLogical = 7;               // was 8 (-12.5%)
        public const int RailBottomPadLogical = 9;             // was 10 (-10.0%)

        // Derived from layout model: horizontal savings = rail(4) + page(4) + settings card pads(4) + col gap(1) = 13px -> 520 - 13 = 507.
        public const int BaseClientLogicalWidth = 507;
        // Fixed 289 logical px: Settings ends at 257 at 96 DPI, with 5 px before the status strip.
        // The layout tests sweep fractional rounding at every Windows DPI from 96 to 288.
        public const int BaseClientLogicalHeight = 289;
        public const int TransientMessageLogicalHeight = 17;   // was 20 (-15.0%; fits 11px bold text)
        public const int TransientMessageBottomMarginLogical = 10; // keeps bottom-anchored text off the window edge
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
            int bottomMargin = UiScale.Pixels(TransientMessageBottomMarginLogical, scale);
            int noticeH = noticeVisible ? UiScale.Pixels(NoticeBarLogicalHeight, scale) : 0;
            return Math.Max(0, clientHeightPx - messageH - bottomMargin - noticeH);
        }

        public const int BehaviorSwitchCount = 5;
        public const int BehaviorPadLogical = 4;
        public const int BehaviorHeadingGapLogical = 4;
        public const int BehaviorSwitchHeightLogical = 28;

        public static int ComputeBehaviorCardHeight(double scale) =>
            2 * UiScale.Pixels(BehaviorPadLogical, scale) + UiScale.Pixels(16, scale) +
            UiScale.Pixels(BehaviorHeadingGapLogical, scale) + BehaviorSwitchCount * UiScale.Pixels(BehaviorSwitchHeightLogical, scale) +
            (BehaviorSwitchCount - 1) * UiScale.Pixels(SettingsRowGapLogical, scale);

        // Exact vertical content bottoms (in scaled px) matching SettingsPage, OverviewPage and AboutPage.
        public static int ComputeSettingsContentBottom(double scale)
        {
            int padY = UiScale.Pixels(PagePadYLogical, scale);
            int gap = UiScale.Pixels(SectionGapLogical, scale);
            int cardPadY = UiScale.Pixels(CardPadYLogical, scale);
            int labH = UiScale.Pixels(16, scale);
            int ctlH = UiScale.Pixels(26, scale);
            int rowGap = UiScale.Pixels(SettingsRowGapLogical, scale);
            int headGap = UiScale.Pixels(SettingsHeadingGapLogical, scale);
            int smallCardH = cardPadY + labH + headGap + ctlH + rowGap + ctlH + cardPadY;
            int rootCardH = cardPadY + labH + headGap + ctlH + cardPadY;
            int portsCardH = smallCardH + 2 * (UiScale.Pixels(SettingsPortHeightLogical, scale) - ctlH)
                + UiScale.Pixels(SettingsPortBottomPadLogical, scale) - cardPadY;
            return padY + Math.Max(portsCardH + smallCardH + gap, ComputeBehaviorCardHeight(scale)) + gap + rootCardH;
        }

        public static void UpdateOverviewLabelPosition(ref int currentY, int nextY, Action invalidate)
        {
            if (currentY == nextY) return;
            currentY = nextY;
            invalidate();
        }

        public static int ComputeOverviewContentBottom(double scale, int conflictCardCount)
        {
            int conflicts = Math.Max(0, Math.Min(2, conflictCardCount));
            int padY = UiScale.Pixels(PagePadYLogical, scale);
            int gap = UiScale.Pixels(SectionGapLogical, scale);
            int card1 = UiScale.Pixels(conflicts >= 1 ? ServerCardConflictHeightLogical : ServerCardRowHeightLogical, scale);
            int card2 = UiScale.Pixels(conflicts >= 2 ? ServerCardConflictHeightLogical : ServerCardRowHeightLogical, scale);
            return padY + card1 + gap + card2 + UiScale.Pixels(OverviewQuickLabelGapLogical, scale) + UiScale.Pixels(OverviewQuickLabelHeightLogical, scale) + UiScale.Pixels(56, scale);
        }

        public static int ComputeAboutContentBottom(double scale, int componentCount)
        {
            int padY = UiScale.Pixels(PagePadYLogical, scale);
            int gap = UiScale.Pixels(SectionGapLogical, scale);
            int idH = UiScale.Pixels(AboutIdCardHeightLogical, scale);
            int compH = UiScale.Pixels(AboutCompCardPadYLogical, scale) + Math.Max(1, componentCount) * UiScale.Pixels(26, scale);
            int btnH = UiScale.Pixels(26, scale);
            return padY + idH + gap + compH + gap + btnH;
        }

        // Actual rendered bottom of AboutPage's footer row, which aligns to the bottom of the page viewport when extra space exists.
        public static int ComputeAboutRenderedContentBottom(double scale, int componentCount, int viewportHeightPx)
        {
            int padY = UiScale.Pixels(PagePadYLogical, scale);
            int gap = UiScale.Pixels(SectionGapLogical, scale);
            int idH = UiScale.Pixels(AboutIdCardHeightLogical, scale);
            int compH = UiScale.Pixels(AboutCompCardPadYLogical, scale) + Math.Max(1, componentCount) * UiScale.Pixels(26, scale);
            int btnH = UiScale.Pixels(26, scale);
            int compBottom = padY + idH + gap + compH;
            int footY = Math.Max(compBottom + gap, viewportHeightPx - padY - btnH);
            return footY + btnH;
        }

        // Anchors the transient status message to the bottom of the content area (above any NoticeBar)
        // with bottomMarginPx below it so the text does not stick to the window edge.
        public static PixelRect ComputeTransientMessageBounds(
            int railWidthPx, int contentWidthPx, int clientHeightPx, int noticeHeightPx, int messageHeightPx, int bottomMarginPx)
        {
            int safeRail = Math.Max(0, railWidthPx);
            int safeContentW = Math.Max(0, contentWidthPx);
            int safeNotice = Math.Max(0, noticeHeightPx);
            int stripBottom = Math.Max(0, clientHeightPx - safeNotice);
            int safeMargin = Math.Max(0, Math.Min(bottomMarginPx, stripBottom));
            int safeMsgH = Math.Max(0, Math.Min(messageHeightPx, stripBottom - safeMargin));
            int y = Math.Max(0, stripBottom - safeMargin - safeMsgH);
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
