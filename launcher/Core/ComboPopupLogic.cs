using System;
using System.Collections.Generic;

namespace SimpleWamp.Core
{
    public enum ComboNavKey { Up, Down, Home, End, PageUp, PageDown }

    public readonly struct PopupPlacement
    {
        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }
        public bool FlippedAbove { get; }

        public PopupPlacement(int x, int y, int width, int height, bool flippedAbove)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
            FlippedAbove = flippedAbove;
        }
    }

    // Pure navigation, hit-testing, typeahead and placement logic for custom dropdown popups.
    public static class ComboPopupLogic
    {
        public const int DefaultMaxVisibleItems = 8;
        public const int WheelDeltaUnit = 120;
        public static readonly TimeSpan DefaultTypeaheadResetWindow = TimeSpan.FromMilliseconds(800);

        public static int ComputePopupHeight(int itemCount, int itemHeightPx, int paddingYPx, int borderPx, int maxVisibleItems = DefaultMaxVisibleItems)
        {
            int count = Math.Max(0, Math.Min(itemCount, Math.Max(1, maxVisibleItems)));
            int safeItemH = Math.Max(1, itemHeightPx);
            int safePad = Math.Max(0, paddingYPx);
            int safeBorder = Math.Max(0, borderPx);
            return count * safeItemH + safePad * 2 + safeBorder * 2;
        }

        public static PopupPlacement ComputePlacement(
            int anchorLeft, int anchorTop, int anchorWidth, int anchorHeight, int popupHeight,
            int workLeft, int workTop, int workRight, int workBottom, int gapPx = 2)
        {
            int width = Math.Max(1, anchorWidth);
            int height = Math.Max(1, popupHeight);
            int gap = Math.Max(0, gapPx);
            int belowY = anchorTop + anchorHeight + gap;
            int aboveY = anchorTop - gap - height;
            int spaceBelow = workBottom - belowY;
            int spaceAbove = anchorTop - gap - workTop;

            bool flipAbove = spaceBelow < height && spaceAbove >= height;
            if (!flipAbove && spaceBelow < height && spaceAbove > spaceBelow)
                flipAbove = true;

            int y = flipAbove ? aboveY : belowY;
            int maxY = Math.Max(workTop, workBottom - height);
            if (y < workTop) y = workTop;
            if (y > maxY) y = maxY;

            int x = anchorLeft;
            int maxX = Math.Max(workLeft, workRight - width);
            if (x > maxX) x = maxX;
            if (x < workLeft) x = workLeft;

            return new PopupPlacement(x, y, width, height, flipAbove);
        }

        public static int HitTestItem(int clientY, int itemCount, int itemHeightPx, int paddingYPx, int borderPx, int scrollOffset = 0)
        {
            if (itemCount <= 0 || itemHeightPx <= 0) return -1;
            int top = Math.Max(0, borderPx) + Math.Max(0, paddingYPx);
            if (clientY < top) return -1;
            int index = scrollOffset + (clientY - top) / itemHeightPx;
            return index >= 0 && index < itemCount ? index : -1;
        }

        public static int Navigate(int currentIndex, int itemCount, ComboNavKey key, int pageSize = DefaultMaxVisibleItems)
        {
            if (itemCount <= 0) return -1;
            int last = itemCount - 1;
            int step = Math.Max(1, pageSize);
            switch (key)
            {
                case ComboNavKey.Home: return 0;
                case ComboNavKey.End: return last;
                case ComboNavKey.Up:
                    if (currentIndex < 0) return last;
                    return Math.Max(0, currentIndex - 1);
                case ComboNavKey.Down:
                    if (currentIndex < 0) return 0;
                    return Math.Min(last, currentIndex + 1);
                case ComboNavKey.PageUp:
                    if (currentIndex < 0) return 0;
                    return Math.Max(0, currentIndex - step);
                case ComboNavKey.PageDown:
                    if (currentIndex < 0) return last;
                    return Math.Min(last, currentIndex + step);
                default:
                    return currentIndex >= 0 && currentIndex <= last ? currentIndex : 0;
            }
        }

        public static int NavigateWheel(int currentIndex, int itemCount, int wheelDelta)
        {
            if (itemCount <= 0) return -1;
            if (wheelDelta == 0) return currentIndex >= 0 && currentIndex < itemCount ? currentIndex : 0;
            int notches = Math.Max(1, Math.Abs(wheelDelta) / WheelDeltaUnit);
            int delta = wheelDelta > 0 ? -notches : notches;
            int start = currentIndex < 0 ? (delta > 0 ? -1 : itemCount) : currentIndex;
            int next = start + delta;
            if (next < 0) return 0;
            if (next >= itemCount) return itemCount - 1;
            return next;
        }

        public static string UpdateTypeaheadBuffer(string currentBuffer, TimeSpan elapsedSinceLastKey, char typedChar, TimeSpan resetWindow)
        {
            if (char.IsControl(typedChar)) return string.Empty;
            string s = typedChar.ToString();
            if (string.IsNullOrEmpty(currentBuffer) || elapsedSinceLastKey > resetWindow)
                return s;
            if (currentBuffer.Length == 1 && string.Equals(currentBuffer, s, StringComparison.CurrentCultureIgnoreCase))
                return currentBuffer;
            return currentBuffer + s;
        }

        public static int FindTypeaheadMatch(IReadOnlyList<string> items, int currentIndex, string prefix)
        {
            if (items == null || items.Count == 0 || string.IsNullOrEmpty(prefix)) return -1;
            int count = items.Count;
            int start = prefix.Length == 1 ? ((currentIndex >= 0 ? currentIndex + 1 : 0) % count) : 0;
            for (int offset = 0; offset < count; offset++)
            {
                int idx = (start + offset) % count;
                string candidate = items[idx];
                if (!string.IsNullOrEmpty(candidate) && candidate.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
                    return idx;
            }
            return -1;
        }
    }
}
