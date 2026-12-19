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
        [InlineData(1.0, 257, 262)]
        [InlineData(1.25, 323, 328)]
        [InlineData(1.5, 385, 393)]
        [InlineData(2.0, 514, 524)]
        public void FiveBehaviorRowsFitInTheExistingClient(double scale, int settingsBottom, int viewport)
        {
            Assert.Equal(5, UiLayout.BehaviorSwitchCount);
            Assert.Equal(28, UiLayout.BehaviorSwitchHeightLogical);
            Assert.True(UiLayout.SettingsRowGapLogical >= 4);
            Assert.Equal(289, UiLayout.BaseClientLogicalHeight);
            Assert.Equal(settingsBottom, UiLayout.ComputeSettingsContentBottom(scale));
            Assert.Equal(viewport, UiLayout.ComputePageViewportHeight(UiScale.Pixels(289, scale), scale, false));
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
        public void TransientMessageAnchorsToBottomWithTenPxMarginAt100Percent()
        {
            int railW = UiLayout.RailLogicalWidth;
            int contentW = UiLayout.BaseClientLogicalWidth - railW;
            int clientH = UiLayout.BaseClientLogicalHeight;
            int msgH = UiLayout.TransientMessageLogicalHeight;
            int bottomMargin = UiLayout.TransientMessageBottomMarginLogical;
            Assert.Equal(10, bottomMargin);

            var rectNoNotice = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, 0, msgH, bottomMargin);
            Assert.Equal((railW, 262, contentW, 17), (rectNoNotice.X, rectNoNotice.Y, rectNoNotice.Width, rectNoNotice.Height));
            Assert.Equal(clientH - bottomMargin, rectNoNotice.Bottom);
            Assert.Equal(UiLayout.ComputePageViewportHeight(clientH, 1.0, noticeVisible: false), rectNoNotice.Y);

            int noticeH = UiLayout.NoticeBarLogicalHeight;
            int clientWithNotice = UiLayout.ComputeRequiredClientLogicalHeight(noticeVisible: true);
            var rectWithNotice = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientWithNotice, noticeH, msgH, bottomMargin);
            Assert.Equal((railW, 262, contentW, 17), (rectWithNotice.X, rectWithNotice.Y, rectWithNotice.Width, rectWithNotice.Height));
            Assert.Equal(clientWithNotice - noticeH - bottomMargin, rectWithNotice.Bottom);
            Assert.Equal(UiLayout.ComputePageViewportHeight(clientWithNotice, 1.0, noticeVisible: true), rectWithNotice.Y);
        }

        [Fact]
        public void TransientMessageBottomAnchorsAcrossAllPagesNoticeStatesAndEveryIntegerDpi()
        {
            for (int dpi = 96; dpi <= 288; dpi++)
            {
                double scale = UiScale.Resolve(dpi, testDpiPercent: null, previewScale: 0);
                int railW = UiScale.Pixels(UiLayout.RailLogicalWidth, scale);
                int clientW = UiScale.Pixels(UiLayout.BaseClientLogicalWidth, scale);
                int contentW = clientW - railW;
                int msgH = UiScale.Pixels(UiLayout.TransientMessageLogicalHeight, scale);
                int bottomMargin = UiScale.Pixels(UiLayout.TransientMessageBottomMarginLogical, scale);
                int minTextH = UiScale.Pixels(15, scale);
                Assert.True(msgH >= minTextH, $"Message height {msgH} too small for 11px text at DPI {dpi}");
                Assert.True(bottomMargin >= 10, $"Bottom margin {bottomMargin} too small at DPI {dpi}");

                foreach (bool noticeVisible in new[] { false, true })
                {
                    int clientH = UiScale.Pixels(UiLayout.ComputeRequiredClientLogicalHeight(noticeVisible), scale);
                    int noticeH = noticeVisible ? UiScale.Pixels(UiLayout.NoticeBarLogicalHeight, scale) : 0;
                    int stripBottom = clientH - noticeH;
                    int viewport = UiLayout.ComputePageViewportHeight(clientH, scale, noticeVisible);

                    var rect = UiLayout.ComputeTransientMessageBounds(railW, contentW, clientH, noticeH, msgH, bottomMargin);
                    Assert.Equal(railW, rect.X);
                    Assert.Equal(contentW, rect.Width);
                    Assert.Equal(msgH, rect.Height);
                    Assert.Equal(viewport, rect.Y);
                    Assert.Equal(stripBottom - bottomMargin, rect.Bottom);
                    Assert.True(rect.Y >= 0 && rect.Bottom <= stripBottom && rect.Bottom < stripBottom,
                        $"Message outside client strip at DPI {dpi}, notice={noticeVisible}");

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
                        Assert.True(rect.Y >= contentBottom,
                            $"Message overlaps content ({rect.Y} < {contentBottom}) at DPI {dpi}, notice={noticeVisible}");
                    }
                }
            }
        }

        [Theory]
        [InlineData(289, 0, 17, 10, 262, 17, 279)]
        [InlineData(317, 28, 17, 10, 262, 17, 279)]
        [InlineData(20, 0, 17, 10, 0, 10, 10)]   // Tight client: preserves bottom margin and clamps height cleanly
        [InlineData(8, 0, 17, 10, 0, 0, 0)]      // Shorter than margin: clamps safely inside client without negative coords
        public void TransientMessageClampsGracefullyWhenAvailableHeightIsTight(
            int clientH, int noticeH, int msgH, int bottomMargin, int expectedY, int expectedH, int expectedBottom)
        {
            var rect = UiLayout.ComputeTransientMessageBounds(48, 459, clientH, noticeH, msgH, bottomMargin);
            Assert.Equal((48, expectedY, 459, expectedH), (rect.X, rect.Y, rect.Width, rect.Height));
            Assert.Equal(expectedBottom, rect.Bottom);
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
