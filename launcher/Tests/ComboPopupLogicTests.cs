using System;
using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class ComboPopupLogicTests
    {
        [Theory]
        [InlineData(0, 22, 4, 1, 10)]
        [InlineData(2, 22, 4, 1, 54)]
        [InlineData(3, 22, 4, 1, 76)]
        [InlineData(12, 22, 4, 1, 186)] // capped at 8 visible items
        public void ComputePopupHeightRespectsMaxVisibleItems(int count, int itemH, int padY, int border, int expected)
        {
            Assert.Equal(expected, ComboPopupLogic.ComputePopupHeight(count, itemH, padY, border));
        }

        [Fact]
        public void ComputePlacementOpensBelowWhenRoomExists()
        {
            var p = ComboPopupLogic.ComputePlacement(
                anchorLeft: 200, anchorTop: 150, anchorWidth: 140, anchorHeight: 26, popupHeight: 76,
                workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1040, gapPx: 2);
            Assert.False(p.FlippedAbove);
            Assert.Equal(200, p.X);
            Assert.Equal(178, p.Y);
            Assert.Equal(140, p.Width);
            Assert.Equal(76, p.Height);
        }

        [Fact]
        public void ComputePlacementFlipsAboveNearBottomScreenEdge()
        {
            var p = ComboPopupLogic.ComputePlacement(
                anchorLeft: 200, anchorTop: 990, anchorWidth: 140, anchorHeight: 26, popupHeight: 76,
                workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1040, gapPx: 2);
            Assert.True(p.FlippedAbove);
            Assert.Equal(200, p.X);
            Assert.Equal(912, p.Y); // 990 - 2 - 76
        }

        [Fact]
        public void ComputePlacementClampsHorizontalBoundsToWorkArea()
        {
            var rightClamped = ComboPopupLogic.ComputePlacement(
                anchorLeft: 1850, anchorTop: 100, anchorWidth: 140, anchorHeight: 26, popupHeight: 76,
                workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1040, gapPx: 2);
            Assert.Equal(1780, rightClamped.X);

            var leftClamped = ComboPopupLogic.ComputePlacement(
                anchorLeft: -20, anchorTop: 100, anchorWidth: 140, anchorHeight: 26, popupHeight: 76,
                workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1040, gapPx: 2);
            Assert.Equal(0, leftClamped.X);
        }

        [Theory]
        [InlineData(0, -1)]   // border
        [InlineData(4, -1)]   // top padding (border=1 + pad=4 -> top=5)
        [InlineData(5, 0)]
        [InlineData(26, 0)]
        [InlineData(27, 1)]
        [InlineData(48, 1)]
        [InlineData(49, 2)]
        [InlineData(70, 2)]
        [InlineData(71, -1)]  // bottom padding
        public void HitTestItemMapsClientYToHoverIndex(int clientY, int expected)
        {
            Assert.Equal(expected, ComboPopupLogic.HitTestItem(clientY, itemCount: 3, itemHeightPx: 22, paddingYPx: 4, borderPx: 1));
        }

        [Theory]
        [InlineData(0, 3, ComboNavKey.Up, 0)]
        [InlineData(2, 3, ComboNavKey.Up, 1)]
        [InlineData(-1, 3, ComboNavKey.Up, 2)]
        [InlineData(0, 3, ComboNavKey.Down, 1)]
        [InlineData(2, 3, ComboNavKey.Down, 2)]
        [InlineData(-1, 3, ComboNavKey.Down, 0)]
        [InlineData(2, 3, ComboNavKey.Home, 0)]
        [InlineData(0, 3, ComboNavKey.End, 2)]
        [InlineData(0, 0, ComboNavKey.Down, -1)]
        public void NavigateHandlesKeyboardMovementAndClamping(int current, int count, ComboNavKey key, int expected)
        {
            Assert.Equal(expected, ComboPopupLogic.Navigate(current, count, key));
        }

        [Theory]
        [InlineData(1, 3, 120, 0)]    // scroll up -> previous item
        [InlineData(0, 3, 120, 0)]    // clamped at top
        [InlineData(1, 3, -120, 2)]   // scroll down -> next item
        [InlineData(2, 3, -120, 2)]   // clamped at bottom
        [InlineData(0, 5, -240, 2)]   // two notches down
        [InlineData(1, 3, 0, 1)]      // zero delta unchanged
        [InlineData(0, 0, -120, -1)]  // empty list
        public void NavigateWheelMovesAndClampsSelection(int current, int count, int delta, int expected)
        {
            Assert.Equal(expected, ComboPopupLogic.NavigateWheel(current, count, delta));
        }

        [Fact]
        public void TypeaheadFindsPrefixAndCyclesSingleCharacterMatches()
        {
            var items = new[] { "System", "Světlý", "Tmavý" };
            Assert.Equal(1, ComboPopupLogic.FindTypeaheadMatch(items, currentIndex: 0, prefix: "s"));
            Assert.Equal(0, ComboPopupLogic.FindTypeaheadMatch(items, currentIndex: 1, prefix: "s"));
            Assert.Equal(2, ComboPopupLogic.FindTypeaheadMatch(items, currentIndex: 0, prefix: "tm"));
            Assert.Equal(-1, ComboPopupLogic.FindTypeaheadMatch(items, currentIndex: 0, prefix: "z"));
        }

        [Fact]
        public void TypeaheadBufferResetsAfterWindowAndCyclesRepeatedInitial()
        {
            var window = TimeSpan.FromMilliseconds(800);
            string b = ComboPopupLogic.UpdateTypeaheadBuffer("", TimeSpan.Zero, 's', window);
            Assert.Equal("s", b);
            // Same initial within window stays 1-char to allow cycling.
            Assert.Equal("s", ComboPopupLogic.UpdateTypeaheadBuffer(b, TimeSpan.FromMilliseconds(200), 'S', window));
            // Different char appends prefix.
            Assert.Equal("sv", ComboPopupLogic.UpdateTypeaheadBuffer(b, TimeSpan.FromMilliseconds(200), 'v', window));
            // After timeout, starts fresh.
            Assert.Equal("t", ComboPopupLogic.UpdateTypeaheadBuffer("sv", TimeSpan.FromMilliseconds(900), 't', window));
        }

        [Fact]
        public void FlatComboPopupHasNoNativeAnimationOrLayeredFadeByConstruction()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string flatCombo = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "Ui", "FlatCombo.cs"));
            Assert.DoesNotContain("AnimateWindow", flatCombo, StringComparison.Ordinal);
            Assert.DoesNotContain(": ComboBox", flatCombo, StringComparison.Ordinal);
            Assert.Contains("WsExNoActivate", flatCombo, StringComparison.Ordinal);
            Assert.Contains("WsExToolWindow", flatCombo, StringComparison.Ordinal);
            Assert.Contains("cp.ExStyle &= ~WsExLayered", flatCombo, StringComparison.Ordinal);
            Assert.Contains("cp.ClassStyle &= ~CsDropShadow", flatCombo, StringComparison.Ordinal);
            Assert.Contains("OptimizedDoubleBuffer", flatCombo, StringComparison.Ordinal);
            Assert.Contains("AccessibleStates.Expanded", flatCombo, StringComparison.Ordinal);
            Assert.Contains("AccessibleStates.Collapsed", flatCombo, StringComparison.Ordinal);
        }

        [Fact]
        public void ComboPopupNeutralizesDpiAutoRescaleAndDetachesHooksInEveryHideClosePath()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string flatCombo = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "Ui", "FlatCombo.cs"));
            // N2: neutralize WinForms automatic DPI rescaling on the popup window.
            Assert.Contains("AutoScaleMode = AutoScaleMode.None;", flatCombo, StringComparison.Ordinal);
            Assert.Contains("WmDpiChanged = 0x02E0", flatCombo, StringComparison.Ordinal);
            Assert.Contains("if (m.Msg == WmDpiChanged)", flatCombo, StringComparison.Ordinal);
            Assert.Contains("protected override void OnDpiChanged(DpiChangedEventArgs e)", flatCombo, StringComparison.Ordinal);
            Assert.Contains("e.Cancel = true;", flatCombo, StringComparison.Ordinal);
            // N3: unconditional hook/message-filter detachment in ClosePopup and every hide/close/dispose path.
            int closeIdx = flatCombo.IndexOf("internal void ClosePopup()", StringComparison.Ordinal);
            int detachIdx = flatCombo.IndexOf("DetachDismissHooks();", closeIdx, StringComparison.Ordinal);
            int earlyReturnIdx = flatCombo.IndexOf("if (!wasOpen) return;", closeIdx, StringComparison.Ordinal);
            Assert.True(closeIdx > 0 && detachIdx > closeIdx && earlyReturnIdx > detachIdx);
            Assert.Contains("protected override void OnHandleDestroyed(EventArgs e) { DetachDismissHooks();", flatCombo, StringComparison.Ordinal);
            Assert.Contains("if (!Visible) owner.DetachDismissHooks();", flatCombo, StringComparison.Ordinal);
            Assert.Contains("protected override void OnFormClosed(FormClosedEventArgs e)", flatCombo, StringComparison.Ordinal);
            Assert.Contains("if (disposing) owner.DetachDismissHooks();", flatCombo, StringComparison.Ordinal);
            Assert.Contains("owner.DetachDismissHooks();\n                    return false;", flatCombo.Replace("\r\n", "\n"), StringComparison.Ordinal);
        }
    }
}
