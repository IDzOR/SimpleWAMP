using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class UiLayoutTests
    {
        [Theory]
        [InlineData(170, 58, 10, 60, 68)]   // English 'Language' at 100%: 58+10 = 68, leaves 102px for combo
        [InlineData(170, 36, 10, 60, 46)]   // Czech 'Motiv'/'Jazyk' at 100%: 36+10 = 46, leaves 124px for 'Podle systému'
        [InlineData(255, 87, 15, 90, 102)]  // English at 150%
        [InlineData(340, 116, 20, 120, 136)] // English at 200%
        public void ComputeLabelColumnWidth_FitsLabelAndGapWhenRoomAvailable(int innerW, int measuredW, int gap, int minFieldW, int expected)
        {
            Assert.Equal(expected, UiLayout.ComputeLabelColumnWidth(innerW, measuredW, gap, minFieldW));
        }

        [Fact]
        public void ComputeLabelColumnWidth_ShrinksFieldBelowPreferredMinToAvoidClippingLabel()
        {
            // Card inner 140px, label 80px + 10px gap = 90px; preferred field min 70px would cap label at 70px (clipped!).
            // Helper shrinks field down to hardMin (min(70, 140/3=46) = 46), allowing 90px for label and 50px for field.
            int colW = UiLayout.ComputeLabelColumnWidth(140, 80, 10, 70);
            Assert.Equal(90, colW);
            Assert.True(140 - colW >= 46);
        }

        [Fact]
        public void ComputeLabelColumnWidth_CapsAtTwoThirdsOnExtremelyNarrowCard()
        {
            int colW = UiLayout.ComputeLabelColumnWidth(90, 100, 10, 60);
            Assert.Equal(60, colW);
        }

        [Fact]
        public void SplitSettingsColumns_UsesDefaultV2RatioWhenBothColumnsFit()
        {
            UiLayout.SplitSettingsColumns(444, 8, leftMinWidth: 162, rightMinWidth: 210, out int left, out int right);
            Assert.Equal(190, left);
            Assert.Equal(246, right);
            Assert.Equal(444 - 8, left + right);
        }

        [Fact]
        public void SplitSettingsColumns_ExpandsLeftColumnWhenWideLabelNeedsSpace()
        {
            UiLayout.SplitSettingsColumns(444, 8, leftMinWidth: 205, rightMinWidth: 210, out int left, out int right);
            Assert.Equal(205, left);
            Assert.Equal(231, right);
            Assert.True(right >= 210);
        }

        [Fact]
        public void SplitSettingsColumns_ExpandsRightColumnWhenLongSwitchLabelNeedsSpace()
        {
            UiLayout.SplitSettingsColumns(444, 8, leftMinWidth: 160, rightMinWidth: 260, out int left, out int right);
            Assert.Equal(176, left);
            Assert.Equal(260, right);
            Assert.True(left >= 160);
        }

        [Theory]
        [InlineData(92, 64, 20, 220, 92)]
        [InlineData(92, 85, 20, 220, 105)]
        [InlineData(92, 240, 20, 220, 220)]
        public void ComputeButtonWidth_GrowsForWideLabelUpToMax(int preferred, int measured, int padding, int maxW, int expected)
        {
            Assert.Equal(expected, UiLayout.ComputeButtonWidth(preferred, measured, padding, maxW));
        }

        [Fact]
        public void OverflowDetectionAndFormatting()
        {
            Assert.False(UiLayout.IsTextOverflowing(58, 58));
            Assert.False(UiLayout.IsTextOverflowing(58, 64));
            Assert.True(UiLayout.IsTextOverflowing(59, 58));
            Assert.Equal("Text overflow: Settings.Label.Language 'Language' (measured 58px > rect 52px)",
                UiLayout.FormatOverflowMessage("Settings.Label.Language", "Language", 58, 52));
        }
    }
}
