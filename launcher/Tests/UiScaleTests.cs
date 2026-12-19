using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class UiScaleTests
    {
        [Theory]
        [InlineData("100", 100)]
        [InlineData("125", 125)]
        [InlineData("150", 150)]
        [InlineData("175", 175)]
        [InlineData("200", 200)]
        [InlineData(" 150 ", 150)]
        public void ParsesAllowedTestDpiOverrides(string raw, int expected)
        {
            Assert.Equal(expected, UiScale.ParseTestDpi(raw));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("96")]
        [InlineData("110")]
        [InlineData("250")]
        [InlineData("-100")]
        [InlineData("abc")]
        [InlineData("+150")]
        public void RejectsUnsupportedTestDpiOverrides(string raw)
        {
            Assert.Null(UiScale.ParseTestDpi(raw));
        }

        [Theory]
        [InlineData(96, null, 0, 1.0)]
        [InlineData(120, null, 0, 1.25)]
        [InlineData(144, null, 0, 1.5)]
        [InlineData(168, null, 0, 1.75)]
        [InlineData(192, null, 0, 2.0)]
        [InlineData(0, null, 0, 1.0)]
        [InlineData(96, 150, 0, 1.5)]
        [InlineData(192, 125, 0, 1.25)]
        [InlineData(192, 125, 2.0, 2.0)]
        public void ResolvesSingleScaleFactorWithPrecedence(int monitorDpi, int? testOverride, double previewScale, double expected)
        {
            Assert.Equal(expected, UiScale.Resolve(monitorDpi, testOverride, previewScale), 4);
        }

        [Theory]
        [InlineData(12, 96, 12)]
        [InlineData(12, 120, 15)]
        [InlineData(12, 144, 18)]
        [InlineData(12, 192, 24)]
        [InlineData(12, 0, 12)]
        [InlineData(12, -1, 12)]
        [InlineData(11, 144, 16)] // Midpoint-to-even, like the rest of the UI.
        [InlineData(15, 120, 19)] // Rounds upward; distinguishes rounding from floor.
        [InlineData(13, 120, 16)]
        [InlineData(12, 288, 36)]
        [InlineData(12, 480, 60)]
        [InlineData(12, 100000, 256)]
        [InlineData(12, int.MaxValue, 256)]
        [InlineData(12, int.MinValue, 12)]
        public void MenuFontUsesEffectiveDpiWithUiRounding(float baseSize, int dpi, float expected)
        {
            Assert.Equal(expected, UiFontPolicy.ScaleSizePxForDpi(baseSize, dpi));
        }

        [Theory]
        [InlineData(144, 0, 18)]
        [InlineData(0, 0, 12)]
        [InlineData(192, 1.25, 15)]
        [InlineData(0, 2.0, 24)]
        public void TrayMenuUsesCursorMonitorDpiExceptWhenRenderingAPreview(int cursorMonitorDpi, double previewScale, float expected)
        {
            Assert.Equal(expected, UiFontPolicy.TrayMenuSizePx(12f, cursorMonitorDpi, previewScale));
        }

        [Theory]
        [InlineData(96, 0)]
        [InlineData(120, 3)]
        [InlineData(144, 6)]
        [InlineData(192, 8)]
        [InlineData(288, 12)]
        public void LogsRowsAddHeightWithoutChangingFont(int dpi, int extra)
        {
            Assert.Equal(extra, UiScale.LogsRowExtraHeight(UiScale.Resolve(dpi, null)));
        }

        [Fact]
        public void LogsRowExtraHeightNeverDecreasesWithDpi()
        {
            for (int dpi = 97; dpi <= 480; dpi++)
                Assert.True(UiScale.LogsRowExtraHeight(dpi / 96.0) >= UiScale.LogsRowExtraHeight((dpi - 1) / 96.0));
        }

        [Theory]
        [InlineData(520, 1.0, 520)]
        [InlineData(520, 1.25, 650)]
        [InlineData(330, 1.5, 495)]
        [InlineData(52, 2.0, 104)]
        public void ScalesLogicalUnitsDeterministically(int logical, double scale, int expected)
        {
            Assert.Equal(expected, UiScale.Pixels(logical, scale));
        }

        [Theory]
        [InlineData(144, false, 24, 54, 760, 434, 784, 488)]
        [InlineData(96, false, 16, 39, 507, 289, 523, 328)]
        [InlineData(120, false, 20, 47, 634, 361, 654, 408)]
        [InlineData(192, true, 32, 70, 1014, 634, 1046, 704)]
        public void ComputesFixedSizeOnlyFromTargetDpiFrameAndNotice(
            int dpi, bool notice, int frameW, int frameH,
            int expectedClientW, int expectedClientH, int expectedWinW, int expectedWinH)
        {
            UiScale.ComputeWindowSizeForDpi(UiLayout.BaseClientLogicalWidth, UiLayout.ComputeRequiredClientLogicalHeight(notice),
                dpi, null, 0, frameW, frameH, out int clientW, out int clientH, out int winW, out int winH);
            Assert.Equal((expectedClientW, expectedClientH), (clientW, clientH));
            Assert.Equal((expectedWinW, expectedWinH), (winW, winH));
        }

        [Fact]
        public void NeedsClientCorrectionRejectsBothOversizedAndUndersizedClients()
        {
            Assert.False(UiScale.NeedsClientCorrection(780, 453, 780, 453, 0, out _, out _));
            Assert.True(UiScale.NeedsClientCorrection(780, 454, 780, 453, 0, out var w, out var h));
            Assert.Equal((780, 453), (w, h));
            Assert.True(UiScale.NeedsClientCorrection(779, 453, 780, 453, 0, out w, out h));
            Assert.Equal((780, 453), (w, h));
        }
    }
}
