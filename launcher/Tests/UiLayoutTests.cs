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

        [Theory]
        [InlineData(1.0)]
        [InlineData(1.25)]
        [InlineData(1.5)]
        [InlineData(1.75)]
        [InlineData(2.0)]
        public void NoticeBarWithoutWindowGrowthWouldClipSettingsContent(double scale)
        {
            // Keep space for the settings cards even when the optional notice is visible.
            int fixedClientH = UiScale.Pixels(UiLayout.BaseClientLogicalHeight, scale);
            int shrunkViewport = UiLayout.ComputePageViewportHeight(fixedClientH, scale, noticeVisible: true);
            int settingsBottom = UiLayout.ComputeSettingsContentBottom(scale);
            Assert.True(UiLayout.IsVerticallyClipped(settingsBottom, shrunkViewport));
        }

        [Theory]
        [InlineData(1.0, false)]
        [InlineData(1.0, true)]
        [InlineData(1.25, false)]
        [InlineData(1.25, true)]
        [InlineData(1.5, false)]
        [InlineData(1.5, true)]
        [InlineData(1.75, false)]
        [InlineData(1.75, true)]
        [InlineData(2.0, false)]
        [InlineData(2.0, true)]
        public void AllThreePagesFitWithoutVerticalClippingWithAndWithoutNoticeBar(double scale, bool noticeVisible)
        {
            int requiredLogicalH = UiLayout.ComputeRequiredClientLogicalHeight(noticeVisible);
            Assert.Equal(UiLayout.BaseClientLogicalHeight + (noticeVisible ? UiLayout.NoticeBarLogicalHeight : 0), requiredLogicalH);
            Assert.Equal(UiLayout.TransientMessageLogicalHeight, UiScale.Pixels(UiLayout.TransientMessageLogicalHeight, 1.0));

            int clientH = UiScale.Pixels(requiredLogicalH, scale);
            int viewport = UiLayout.ComputePageViewportHeight(clientH, scale, noticeVisible);

            Assert.False(UiLayout.IsVerticallyClipped(UiLayout.ComputeSettingsContentBottom(scale), viewport));
            Assert.False(UiLayout.IsVerticallyClipped(UiLayout.ComputeOverviewContentBottom(scale, 0), viewport));
            Assert.False(UiLayout.IsVerticallyClipped(UiLayout.ComputeOverviewContentBottom(scale, 1), viewport));
            Assert.False(UiLayout.IsVerticallyClipped(UiLayout.ComputeOverviewContentBottom(scale, 2), viewport));
            Assert.False(UiLayout.IsVerticallyClipped(UiLayout.ComputeAboutContentBottom(scale, 5), viewport));
        }

        [Theory]
        [InlineData("en")]
        [InlineData("cs")]
        public void AllPagesFitWithoutVerticalClippingAcrossEveryIntegerDpi(string lang)
        {
            var localizer = Localizer.Load(System.AppContext.BaseDirectory, lang);
            Assert.False(string.IsNullOrEmpty(localizer.Get("WebRoot")));
            Assert.False(string.IsNullOrEmpty(localizer.Get("QuickActions")));
            Assert.False(string.IsNullOrEmpty(localizer.Get("License")));

            for (int dpi = 96; dpi <= 288; dpi++)
            {
                double scale = UiScale.Resolve(dpi, testDpiPercent: null, previewScale: 0);
                foreach (bool noticeVisible in new[] { false, true })
                {
                    int clientH = UiScale.Pixels(UiLayout.ComputeRequiredClientLogicalHeight(noticeVisible), scale);
                    int viewport = UiLayout.ComputePageViewportHeight(clientH, scale, noticeVisible);
                    int maxAllowedBottom = viewport - 1;

                    int settingsBottom = UiLayout.ComputeSettingsContentBottom(scale);
                    Assert.True(settingsBottom <= maxAllowedBottom,
                        $"[{lang}] Settings clips at DPI {dpi} (notice={noticeVisible}): bottom {settingsBottom} > viewport-1 {maxAllowedBottom}");
                    Assert.True(settingsBottom <= clientH - 1,
                        $"[{lang}] Settings clips client at DPI {dpi} (notice={noticeVisible}): bottom {settingsBottom} > client-1 {clientH - 1}");

                    for (int conflicts = 0; conflicts <= 2; conflicts++)
                    {
                        int overviewBottom = UiLayout.ComputeOverviewContentBottom(scale, conflicts);
                        Assert.True(overviewBottom <= maxAllowedBottom,
                            $"[{lang}] Overview({conflicts}) clips at DPI {dpi} (notice={noticeVisible}): bottom {overviewBottom} > viewport-1 {maxAllowedBottom}");
                        Assert.True(overviewBottom <= clientH - 1,
                            $"[{lang}] Overview({conflicts}) clips client at DPI {dpi} (notice={noticeVisible}): bottom {overviewBottom} > client-1 {clientH - 1}");
                    }

                    int aboutBottom = UiLayout.ComputeAboutContentBottom(scale, 5);
                    Assert.True(aboutBottom <= maxAllowedBottom,
                        $"[{lang}] About clips at DPI {dpi} (notice={noticeVisible}): bottom {aboutBottom} > viewport-1 {maxAllowedBottom}");
                    Assert.True(aboutBottom <= clientH - 1,
                        $"[{lang}] About clips client at DPI {dpi} (notice={noticeVisible}): bottom {aboutBottom} > client-1 {clientH - 1}");
                }
            }
        }

        [Fact]
        public void TransientMessageVerticallyCentersInFreeStripAt100Percent()
        {
            int railW = UiLayout.RailLogicalWidth;
            int contentW = UiLayout.BaseClientLogicalWidth - railW;
            int clientH = UiLayout.BaseClientLogicalHeight;
            int msgH = UiLayout.TransientMessageLogicalHeight;
            int viewport = UiLayout.ComputePageViewportHeight(clientH, 1.0, noticeVisible: false);

            var settingsRect = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, 0, UiLayout.ComputeSettingsContentBottom(1.0), msgH);
            Assert.Equal((railW, 263, contentW, msgH), (settingsRect.X, settingsRect.Y, settingsRect.Width, settingsRect.Height));

            var overview0Rect = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, 0, UiLayout.ComputeOverviewContentBottom(1.0, 0), msgH);
            Assert.Equal((railW, 236, contentW, msgH), (overview0Rect.X, overview0Rect.Y, overview0Rect.Width, overview0Rect.Height));

            var overview1Rect = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, 0, UiLayout.ComputeOverviewContentBottom(1.0, 1), msgH);
            Assert.Equal((railW, 246, contentW, msgH), (overview1Rect.X, overview1Rect.Y, overview1Rect.Width, overview1Rect.Height));

            var overview2Rect = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, 0, UiLayout.ComputeOverviewContentBottom(1.0, 2), msgH);
            Assert.Equal((railW, 256, contentW, msgH), (overview2Rect.X, overview2Rect.Y, overview2Rect.Width, overview2Rect.Height));

            var aboutRect = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, 0, UiLayout.ComputeAboutRenderedContentBottom(1.0, 5, viewport), msgH);
            Assert.Equal((railW, 267, contentW, msgH), (aboutRect.X, aboutRect.Y, aboutRect.Width, aboutRect.Height));
        }

        [Fact]
        public void TransientMessageCentersAcrossAllPagesNoticeStatesAndEveryIntegerDpi()
        {
            for (int dpi = 96; dpi <= 288; dpi++)
            {
                double scale = UiScale.Resolve(dpi, testDpiPercent: null, previewScale: 0);
                int railW = UiScale.Pixels(UiLayout.RailLogicalWidth, scale);
                int clientW = UiScale.Pixels(UiLayout.BaseClientLogicalWidth, scale);
                int contentW = clientW - railW;
                int msgH = UiScale.Pixels(UiLayout.TransientMessageLogicalHeight, scale);
                int minTextH = UiScale.Pixels(15, scale);
                Assert.True(msgH >= minTextH, $"Message height {msgH} too small for 11px text at DPI {dpi}");

                foreach (bool noticeVisible in new[] { false, true })
                {
                    int clientH = UiScale.Pixels(UiLayout.ComputeRequiredClientLogicalHeight(noticeVisible), scale);
                    int noticeH = noticeVisible ? UiScale.Pixels(UiLayout.NoticeBarLogicalHeight, scale) : 0;
                    int stripBottom = clientH - noticeH;
                    int viewport = UiLayout.ComputePageViewportHeight(clientH, scale, noticeVisible);

                    int[] bottoms =
                    {
                        UiLayout.ComputeSettingsContentBottom(scale),
                        UiLayout.ComputeOverviewContentBottom(scale, 0),
                        UiLayout.ComputeOverviewContentBottom(scale, 1),
                        UiLayout.ComputeOverviewContentBottom(scale, 2),
                        UiLayout.ComputeAboutRenderedContentBottom(scale, 5, viewport)
                    };

                    foreach (int contentBottom in bottoms)
                    {
                        var rect = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, noticeH, contentBottom, msgH);
                        Assert.Equal(railW, rect.X);
                        Assert.Equal(contentW, rect.Width);
                        Assert.Equal(msgH, rect.Height);
                        Assert.True(rect.Y >= contentBottom, $"Message overlaps content ({rect.Y} < {contentBottom}) at DPI {dpi}, notice={noticeVisible}");
                        Assert.True(rect.Bottom <= stripBottom, $"Message clips below strip ({rect.Bottom} > {stripBottom}) at DPI {dpi}, notice={noticeVisible}");
                        int topGap = rect.Y - contentBottom;
                        int bottomGap = stripBottom - rect.Bottom;
                        Assert.True(System.Math.Abs(topGap - bottomGap) <= 1,
                            $"Message not centered (topGap={topGap}, bottomGap={bottomGap}) at DPI {dpi}, notice={noticeVisible}");
                    }
                }
            }
        }

        [Theory]
        [InlineData(296, 0, 285, 20, 276, 20)]   // Strip (11px) < msgH (20px): fall back to bottom-aligned
        [InlineData(324, 28, 285, 20, 276, 20)]  // Same with NoticeBar visible
        [InlineData(296, 0, 296, 20, 276, 20)]   // Zero free strip: fall back to bottom-aligned
        public void TransientMessageFallsBackToBottomAlignedWhenStripIsSmallerThanMessageHeight(
            int clientH, int noticeH, int contentBottom, int msgH, int expectedY, int expectedH)
        {
            var rect = UiLayout.ComputeTransientMessageBounds(52, 468, clientH, noticeH, contentBottom, msgH);
            Assert.Equal((52, expectedY, 468, expectedH), (rect.X, rect.Y, rect.Width, rect.Height));
            Assert.Equal(clientH - noticeH, rect.Bottom);
        }

        [Fact]
        public void VerticalClipMessageFormatting()
        {
            Assert.True(UiLayout.IsVerticallyClipped(289, 274));
            Assert.False(UiLayout.IsVerticallyClipped(289, 302));
            Assert.Equal("Text overflow: Settings.Status vertical clip (bottom 289px > viewport 274px)",
                UiLayout.FormatVerticalClipMessage("Settings.Status", 289, 274));
        }

        [Fact]
        public void AboutPageComponentsUsePlainTextRowsWithoutComponentIcons()
        {
            string aboutPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                System.AppContext.BaseDirectory, "..", "..", "..", "..", "App", "Ui", "AboutPage.cs"));
            string code = System.IO.File.ReadAllText(aboutPath);
            Assert.DoesNotContain("SvgIcons.Draw", code, System.StringComparison.Ordinal);
            Assert.DoesNotContain("UiIcon.Feather", code, System.StringComparison.Ordinal);
            Assert.DoesNotContain("UiIcon.Database", code, System.StringComparison.Ordinal);
            Assert.Contains("DrawLogoGlow", code, System.StringComparison.Ordinal);
            Assert.Contains("BrandIcons.DrawLogo", code, System.StringComparison.Ordinal);
            Assert.Contains("githubButton", code, System.StringComparison.Ordinal);
        }
    }
}
