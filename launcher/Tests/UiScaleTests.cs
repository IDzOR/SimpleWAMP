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
        [InlineData(520, 1.0, 520)]
        [InlineData(520, 1.25, 650)]
        [InlineData(330, 1.5, 495)]
        [InlineData(52, 2.0, 104)]
        public void ScalesLogicalUnitsDeterministically(int logical, double scale, int expected)
        {
            Assert.Equal(expected, UiScale.Pixels(logical, scale));
        }

        [Theory]
        [InlineData(144, 24, 54, 780, 495, 804, 549)]  // 100 -> 150%
        [InlineData(96, 16, 39, 520, 330, 536, 369)]   // 150 -> 100%
        [InlineData(120, 20, 47, 650, 412, 670, 459)]  // 200 -> 125%
        [InlineData(192, 32, 70, 1040, 660, 1072, 730)] // 100 -> 200%
        public void ComputesWindowSizeFromTargetDpiFrameWithoutOldChromeArithmetic(
            int targetDpi, int frameW, int frameH,
            int expectedClientW, int expectedClientH, int expectedWinW, int expectedWinH)
        {
            UiScale.ComputeWindowSizeForDpi(520, 330, targetDpi, null, 0, frameW, frameH,
                out int clientW, out int clientH, out int winW, out int winH);
            Assert.Equal((expectedClientW, expectedClientH), (clientW, clientH));
            Assert.Equal((expectedWinW, expectedWinH), (winW, winH));
        }

        [Theory]
        // 100 -> 150%: Windows suggests 804x549 at (200, 100) matching new frame.
        [InlineData(200, 100, 804, 549, 804, 549, 200, 100, 804, 549)]
        // 150 -> 100%: Windows shrinks rect to 536x369; min at 100% is 536x369.
        [InlineData(120, 80, 536, 369, 536, 369, 120, 80, 536, 369)]
        // 200 -> 125%: Windows suggests slightly narrow 664x452; clamped up to new-DPI minimum 670x459.
        [InlineData(50, 60, 664, 452, 670, 459, 50, 60, 670, 459)]
        // User resized window wider before move: larger suggested size is preserved.
        [InlineData(10, 20, 900, 600, 670, 459, 10, 20, 900, 600)]
        // Empty suggested size falls back cleanly to new-DPI minimum.
        [InlineData(10, 20, 0, 0, 536, 369, 10, 20, 536, 369)]
        public void ComputeDpiChangedBoundsUsesSuggestedRectAndClampsToNewDpiMinimum(
            int sLeft, int sTop, int sW, int sH, int minW, int minH,
            int expX, int expY, int expW, int expH)
        {
            UiScale.ComputeDpiChangedBounds(sLeft, sTop, sW, sH, minW, minH,
                out int x, out int y, out int w, out int h);
            Assert.Equal((expX, expY, expW, expH), (x, y, w, h));
        }

        [Fact]
        public void NeedsClientCorrectionDetectsShortClientBeyondOnePixelTolerance()
        {
            Assert.False(UiScale.NeedsClientCorrection(780, 495, 780, 495, 1, out _, out _));
            Assert.False(UiScale.NeedsClientCorrection(779, 494, 780, 495, 1, out _, out _));
            Assert.True(UiScale.NeedsClientCorrection(772, 475, 780, 495, 1, out int w, out int h));
            Assert.Equal((780, 495), (w, h));
        }
    }
}
