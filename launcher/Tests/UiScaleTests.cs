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
        [InlineData(144, false, 24, 54, 780, 453, 804, 507)]
        [InlineData(96, false, 16, 39, 520, 302, 536, 341)]
        [InlineData(120, false, 20, 47, 650, 378, 670, 425)]
        [InlineData(192, true, 32, 70, 1040, 660, 1072, 730)]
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
