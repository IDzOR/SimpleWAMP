using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleWamp.Core;
using Xunit;

// Deterministic regression checks for rail status, popup logic, logo colors and DPI scaling,
// runnable without WinForms or a package outside this checkout.
namespace SimpleWamp.Tests.Tester
{
    internal static class UiRegressionFixtures
    {
        public static IEnumerable<string> AppSources() =>
            Directory.EnumerateFiles(Path.Combine(Repo.Root, "launcher", "App"), "*.cs", SearchOption.AllDirectories)
                .Where(f =>
                {
                    string normalized = f.Replace('\\', '/');
                    return !normalized.Contains("/obj/") && !normalized.Contains("/bin/");
                });

        public static double Lin(int v)
        {
            double c = v / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        public static double Lum(int rgb) =>
            0.2126 * Lin((rgb >> 16) & 255) + 0.7152 * Lin((rgb >> 8) & 255) + 0.0722 * Lin(rgb & 255);
    }

    public class OverviewRepaintTests
    {
        [Fact]
        public void ConflictCardsMoveTheHeadingAndInvalidateOnBothTransitions()
        {
            int LabelY(int conflicts) => UiLayout.ComputeOverviewContentBottom(1, conflicts)
                - UiLayout.OverviewQuickLabelHeightLogical - 56;
            int normalY = LabelY(0), blockedY = LabelY(2);
            Assert.True(blockedY > normalY);
            int y = blockedY;
            var invalidatedAt = new List<int>();
            void Invalidate() => invalidatedAt.Add(y);

            UiLayout.UpdateOverviewLabelPosition(ref y, normalY, Invalidate);
            Assert.Equal(normalY, y);
            UiLayout.UpdateOverviewLabelPosition(ref y, normalY, Invalidate);
            UiLayout.UpdateOverviewLabelPosition(ref y, blockedY, Invalidate);
            Assert.Equal(blockedY, y);
            Assert.Equal(new[] { normalY, blockedY }, invalidatedAt);

            var overview = Repo.Read("launcher", "App", "Ui", "OverviewPage.cs");
            Assert.Contains("UiLayout.UpdateOverviewLabelPosition(ref quickLabelY, labelY, Invalidate);", overview);
            var view = Repo.Read("launcher", "App", "LauncherView.cs");
            Assert.Contains("if (conflictChanged && theme != null) overviewPage.LayoutChildren();", view);
        }
    }

    public class StateRelayoutAuditTests
    {
        [Fact]
        public void OtherStateDrivenRelayoutsAlreadyInvalidateTheirOwnPaint()
        {
            var server = Repo.Read("launcher", "App", "Ui", "ServerCard.cs");
            Assert.Matches(@"if \(conflictChanged && theme != null\) LayoutChildren\(\);\s+Invalidate\(\);", server);
            var settings = Repo.Read("launcher", "App", "Ui", "SettingsPage.cs");
            Assert.Matches(@"if \(relocalize && theme != null\) LayoutChildren\(\);\s+if \(relocalize\) Invalidate\(\);", settings);
            var notice = Repo.Read("launcher", "App", "Ui", "NoticeBar.cs");
            Assert.Matches(@"Visible = !string.IsNullOrEmpty\(message\);\s+if \(theme != null\) LayoutChildren\(\);\s+Invalidate\(\);", notice);
        }
    }

    public class BusyFieldStyleTests
    {
        [Fact]
        public void BusyFieldUsesConflictBorderAtInvalidWidth()
        {
            var field = Repo.Read("launcher", "App", "Ui", "FieldBox.cs");
            var busy = field.IndexOf("state == FieldState.Busy ? theme.AmberBorder", System.StringComparison.Ordinal);
            var focused = field.IndexOf("Input.Focused ? theme.Accent", System.StringComparison.Ordinal);
            Assert.True(busy >= 0 && focused > busy, "A focused busy port must still use the amber border");
            Assert.Contains("state == FieldState.Invalid || state == FieldState.Busy || Input.Focused", field);
        }
    }

    public class LivePortWarningWiringTests
    {
        [Fact]
        public void ServiceStatusUpdatesUseThePortProbeInsteadOfClearingTheStrip()
        {
            var view = Repo.Read("launcher", "App", "LauncherView.cs");
            var update = view.Substring(view.IndexOf("internal void SetServer(", System.StringComparison.Ordinal));
            update = update.Substring(0, update.IndexOf("private void SyncServerCards()", System.StringComparison.Ordinal));
            Assert.Contains("settingsPage.SetPortServiceState(", update);
            Assert.DoesNotContain("UpdateLivePortConflict(", update);
        }
    }

    public class RailStatusOracleTests
    {
        private static RailIconState Oracle(ServerStatus s, bool conflictPending, bool failed)
        {
            var transition = new[] { ServerStatus.Starting, ServerStatus.Stopping, ServerStatus.Restarting };
            if (transition.Contains(s)) return RailIconState.Transition;
            switch (s)
            {
                case ServerStatus.Running: return RailIconState.Running;
                case ServerStatus.Unresponsive: return RailIconState.Warning;
            }
            if (failed) return RailIconState.Error;
            if (conflictPending) return RailIconState.Warning;
            return RailIconState.Stopped;
        }

        public static IEnumerable<object[]> All()
        {
            foreach (ServerStatus s in Enum.GetValues(typeof(ServerStatus)))
                foreach (bool c in new[] { false, true })
                    foreach (bool f in new[] { false, true })
                        yield return new object[] { s, c, f };
        }

        [Theory, MemberData(nameof(All))]
        public void MapEqualsOracleForEveryInput(ServerStatus s, bool c, bool f) =>
            Assert.Equal(Oracle(s, c, f), RailStatus.Map(s, c, f));

        [Fact]
        public void EnumHasExactlySixServerStatusesAndFiveRailStates()
        {
            Assert.Equal(6, Enum.GetValues(typeof(ServerStatus)).Length);
            Assert.Equal(5, Enum.GetValues(typeof(RailIconState)).Length);
        }

        [Fact]
        public void ColoursAreTheAddendumPaletteAndStoppedHasNoFixedColour()
        {
            Assert.Equal(0x3CCB6A, RailStatus.ColorRgb(RailIconState.Running));
            Assert.Equal(0xEF4444, RailStatus.ColorRgb(RailIconState.Error));
            Assert.Equal(0xF5A800, RailStatus.ColorRgb(RailIconState.Warning));
            Assert.Equal(0x38BDF8, RailStatus.ColorRgb(RailIconState.Transition));
            Assert.Null(RailStatus.ColorRgb(RailIconState.Stopped));
            Assert.Equal(4, new[] { RailStatus.RunningRgb, RailStatus.ErrorRgb, RailStatus.WarningRgb, RailStatus.TransitionRgb }.Distinct().Count());
        }

        [Fact]
        public void RailPaletteAgreesWithTrayErrorRed()
        {
            Assert.Equal(TrayStatus.ErrorBarRgb, RailStatus.ErrorRgb);
        }

        [Fact]
        public void UiOnlyPaintsStoppedWithThemeGrey()
        {
            var nav = Repo.Read("launcher", "App", "Ui", "NavRail.cs");
            Assert.Contains(": theme.Gray;", nav);
            Assert.Contains("RailStatus.ColorRgb(state) is int rgb", nav);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("cs")]
        public void AccessibleNameIsNeverEmptyAndRunningAndErrorAreDistinct(string lang)
        {
            var t = Localizer.Load(AppContext.BaseDirectory, lang);
            foreach (object[] a in All())
            {
                var s = (ServerStatus)a[0];
                bool c = (bool)a[1], f = (bool)a[2];
                string n = RailStatus.FormatAccessibleName("Apache", s, c, f, t);
                Assert.StartsWith("Apache: ", n);
                Assert.True(n.Length > "Apache: ".Length + 2, n);
                string running = "Apache: " + t.Get("Running");
                Assert.Equal(s == ServerStatus.Running, n == running);
            }
            Assert.Equal("Service: Stopped", RailStatus.FormatAccessibleName(null, ServerStatus.Stopped, false, false, null));
            Assert.Equal("Apache: " + t.Get("Error"), RailStatus.FormatAccessibleName("Apache", ServerStatus.Stopped, false, true, t));
        }

        [Fact]
        public void AccessibleNameWithoutLocalizerUsesStateName() =>
            Assert.Equal("MariaDB: Warning", RailStatus.FormatAccessibleName("MariaDB", ServerStatus.Unresponsive, false, false, null));
    }

    public class ComboPopupOracleTests
    {
        private static (int y, bool above) PlaceOracle(int aTop, int aH, int popH, int wTop, int wBot, int gap)
        {
            int below = aTop + aH + gap, above = aTop - gap - popH;
            bool fitsBelow = below + popH <= wBot, fitsAbove = above >= wTop;
            if (fitsBelow) return (Math.Max(wTop, below), false);
            if (fitsAbove) return (Math.Max(wTop, Math.Min(above, wBot - popH)), true);
            int roomBelow = wBot - below, roomAbove = aTop - gap - wTop;
            bool useAbove = roomAbove > roomBelow;
            int y = useAbove ? above : below;
            y = Math.Min(y, wBot - popH);
            y = Math.Max(y, wTop);
            return (y, useAbove);
        }

        [Fact]
        public void PlacementMatchesBruteForceOracleOnRandomScreens()
        {
            var rnd = new Random(20261206);
            for (int i = 0; i < 20000; i++)
            {
                int wTop = rnd.Next(-200, 200), wH = rnd.Next(120, 1600), wBot = wTop + wH;
                int aH = rnd.Next(16, 60), aTop = rnd.Next(wTop - 30, wBot + 30), popH = rnd.Next(30, 300), gap = rnd.Next(0, 6);
                int wL = rnd.Next(-100, 100), wR = wL + rnd.Next(150, 2000), aL = rnd.Next(wL - 50, wR + 50), aW = rnd.Next(40, 220);
                var p = ComboPopupLogic.ComputePlacement(aL, aTop, aW, aH, popH, wL, wTop, wR, wBot, gap);
                var o = PlaceOracle(aTop, aH, popH, wTop, wBot, gap);
                Assert.True((o.y, o.above) == (p.Y, p.FlippedAbove),
                    $"#{i} a=({aL},{aTop},{aW},{aH}) pop={popH} work=({wL},{wTop},{wR},{wBot}) gap={gap}: got y={p.Y} above={p.FlippedAbove}, oracle {o.y} {o.above}");
                Assert.Equal(aW, p.Width);
                Assert.Equal(popH, p.Height);
                Assert.True(p.X >= wL || aW > wR - wL);
                Assert.True(p.X + p.Width <= wR || aW > wR - wL);
                if (popH <= wBot - wTop)
                    Assert.True(p.Y >= wTop && p.Y + p.Height <= wBot, $"popup leaves work area #{i}");
            }
        }

        [Fact]
        public void PlacementEdgeCasesAtScreenBorders()
        {
            var p = ComboPopupLogic.ComputePlacement(10, 700, 100, 26, 76, 0, 0, 1000, 768, 2);
            Assert.True(p.FlippedAbove);
            Assert.Equal(700 - 2 - 76, p.Y);
            p = ComboPopupLogic.ComputePlacement(10, 600, 100, 26, 140, 0, 0, 1000, 768, 2);
            Assert.False(p.FlippedAbove);
            Assert.Equal(628, p.Y);
            p = ComboPopupLogic.ComputePlacement(10, 600, 100, 26, 141, 0, 0, 1000, 768, 2);
            Assert.True(p.FlippedAbove);
            p = ComboPopupLogic.ComputePlacement(950, 100, 100, 26, 76, 0, 0, 1000, 768, 2);
            Assert.Equal(900, p.X);
            p = ComboPopupLogic.ComputePlacement(-40, 100, 100, 26, 76, 0, 0, 1000, 768, 2);
            Assert.Equal(0, p.X);
            p = ComboPopupLogic.ComputePlacement(-1500, 1000, 200, 26, 90, -1920, 0, 0, 1080, 2);
            Assert.True(p.FlippedAbove);
            Assert.Equal(-1500, p.X);
        }

        [Fact]
        public void PopupHeightFormulaAndCap()
        {
            Assert.Equal(3 * 22 + 8 + 2, ComboPopupLogic.ComputePopupHeight(3, 22, 4, 1));
            Assert.Equal(2 * 22 + 8 + 2, ComboPopupLogic.ComputePopupHeight(2, 22, 4, 1));
            Assert.Equal(8 * 22 + 10, ComboPopupLogic.ComputePopupHeight(50, 22, 4, 1));
            Assert.Equal(10, ComboPopupLogic.ComputePopupHeight(0, 22, 4, 1));
            Assert.Equal(3 * 44 + 16 + 4, ComboPopupLogic.ComputePopupHeight(3, 44, 8, 2));
        }

        [Fact]
        public void HitTestBoundaries()
        {
            Assert.Equal(-1, ComboPopupLogic.HitTestItem(0, 3, 22, 4, 1));
            Assert.Equal(-1, ComboPopupLogic.HitTestItem(4, 3, 22, 4, 1));
            Assert.Equal(0, ComboPopupLogic.HitTestItem(5, 3, 22, 4, 1));
            Assert.Equal(0, ComboPopupLogic.HitTestItem(26, 3, 22, 4, 1));
            Assert.Equal(1, ComboPopupLogic.HitTestItem(27, 3, 22, 4, 1));
            Assert.Equal(2, ComboPopupLogic.HitTestItem(70, 3, 22, 4, 1));
            Assert.Equal(-1, ComboPopupLogic.HitTestItem(71, 3, 22, 4, 1));
            Assert.Equal(-1, ComboPopupLogic.HitTestItem(75, 3, 22, 4, 1));
            Assert.Equal(-1, ComboPopupLogic.HitTestItem(30, 0, 22, 4, 1));
            Assert.Equal(-1, ComboPopupLogic.HitTestItem(30, 3, 0, 4, 1));
            Assert.Equal(-1, ComboPopupLogic.HitTestItem(-5, 3, 22, 4, 1));
        }

        [Fact]
        public void HitTestAgreesWithPaintGeometryRowByRow()
        {
            foreach (double s in new[] { 1.0, 1.5, 2.0 })
            {
                int h = Math.Max(16, UiScale.Pixels(22, s));
                int pad = UiScale.Pixels(4, s);
                int bd = Math.Max(1, (int)Math.Round(s));
                for (int i = 0; i < 3; i++)
                    for (int y = bd + pad + i * h; y < bd + pad + (i + 1) * h; y++)
                        Assert.Equal(i, ComboPopupLogic.HitTestItem(y, 3, h, pad, bd));
            }
        }

        [Theory]
        [InlineData(ComboNavKey.Down, 0, 3, 1)]
        [InlineData(ComboNavKey.Down, 2, 3, 2)]
        [InlineData(ComboNavKey.Down, -1, 3, 0)]
        [InlineData(ComboNavKey.Up, 2, 3, 1)]
        [InlineData(ComboNavKey.Up, 0, 3, 0)]
        [InlineData(ComboNavKey.Up, -1, 3, 2)]
        [InlineData(ComboNavKey.Home, 2, 3, 0)]
        [InlineData(ComboNavKey.End, 0, 3, 2)]
        [InlineData(ComboNavKey.PageDown, 0, 20, 8)]
        [InlineData(ComboNavKey.PageDown, 15, 20, 19)]
        [InlineData(ComboNavKey.PageUp, 3, 20, 0)]
        [InlineData(ComboNavKey.PageUp, 19, 20, 11)]
        [InlineData(ComboNavKey.Down, 0, 0, -1)]
        [InlineData(ComboNavKey.Home, 0, 0, -1)]
        [InlineData(ComboNavKey.Down, 0, 1, 0)]
        [InlineData(ComboNavKey.Up, 0, 1, 0)]
        public void NavigateTable(ComboNavKey k, int cur, int n, int expected) =>
            Assert.Equal(expected, ComboPopupLogic.Navigate(cur, n, k));

        [Fact]
        public void NavigateNeverLeavesRangeForAnyStartAndKey()
        {
            foreach (ComboNavKey k in Enum.GetValues(typeof(ComboNavKey)))
                for (int n = 1; n <= 12; n++)
                    for (int cur = -1; cur < n; cur++)
                        Assert.InRange(ComboPopupLogic.Navigate(cur, n, k), 0, n - 1);
        }

        [Theory]
        [InlineData(1, 120, 3, 0)]
        [InlineData(1, -120, 3, 2)]
        [InlineData(0, 120, 3, 0)]
        [InlineData(2, -120, 3, 2)]
        [InlineData(0, -240, 5, 2)]
        [InlineData(4, 360, 5, 1)]
        [InlineData(-1, -120, 3, 0)]
        [InlineData(-1, 120, 3, 2)]
        [InlineData(1, 30, 3, 0)]
        public void WheelTable(int cur, int delta, int n, int expected) =>
            Assert.Equal(expected, ComboPopupLogic.NavigateWheel(cur, n, delta));

        [Fact]
        public void WheelZeroDeltaAndEmpty()
        {
            Assert.Equal(1, ComboPopupLogic.NavigateWheel(1, 3, 0));
            Assert.Equal(0, ComboPopupLogic.NavigateWheel(7, 3, 0));
            Assert.Equal(-1, ComboPopupLogic.NavigateWheel(0, 0, 120));
        }

        private static readonly string[] Items = { "System", "Light", "Dark", "Sepia", "Slate" };

        [Fact]
        public void TypeaheadFirstLetterCyclesThroughMatches()
        {
            var w = ComboPopupLogic.DefaultTypeaheadResetWindow;
            string b = ComboPopupLogic.UpdateTypeaheadBuffer("", TimeSpan.MaxValue, 's', w);
            Assert.Equal("s", b);
            int i = ComboPopupLogic.FindTypeaheadMatch(Items, 0, b);
            Assert.Equal(3, i);
            b = ComboPopupLogic.UpdateTypeaheadBuffer(b, TimeSpan.FromMilliseconds(100), 's', w);
            Assert.Equal("s", b);
            Assert.Equal(4, ComboPopupLogic.FindTypeaheadMatch(Items, i, b));
            Assert.Equal(0, ComboPopupLogic.FindTypeaheadMatch(Items, 4, b));
        }

        [Fact]
        public void TypeaheadMultiLetterPrefixAndReset()
        {
            var w = ComboPopupLogic.DefaultTypeaheadResetWindow;
            string b = ComboPopupLogic.UpdateTypeaheadBuffer("s", TimeSpan.FromMilliseconds(100), 'l', w);
            Assert.Equal("sl", b);
            Assert.Equal(4, ComboPopupLogic.FindTypeaheadMatch(Items, 0, b));
            Assert.Equal("d", ComboPopupLogic.UpdateTypeaheadBuffer("sl", TimeSpan.FromMilliseconds(801), 'd', w));
            Assert.Equal("sld", ComboPopupLogic.UpdateTypeaheadBuffer("sl", TimeSpan.FromMilliseconds(800), 'd', w));
            Assert.Equal(string.Empty, ComboPopupLogic.UpdateTypeaheadBuffer("s", TimeSpan.Zero, '\t', w));
            Assert.Equal(-1, ComboPopupLogic.FindTypeaheadMatch(Items, 0, "zz"));
            Assert.Equal(-1, ComboPopupLogic.FindTypeaheadMatch(Items, 0, ""));
            Assert.Equal(-1, ComboPopupLogic.FindTypeaheadMatch(null, 0, "s"));
            Assert.Equal(-1, ComboPopupLogic.FindTypeaheadMatch(new string[0], 0, "s"));
        }

        [Fact]
        public void TypeaheadIsCaseInsensitiveAndMatchesPrefixOnly()
        {
            Assert.Equal(2, ComboPopupLogic.FindTypeaheadMatch(Items, -1, "DA"));
            Assert.Equal(-1, ComboPopupLogic.FindTypeaheadMatch(Items, -1, "ark"));
        }

        [Fact]
        public void TypeaheadCzechItemsFirstLetter()
        {
            var cs = new[] { "Podle systému", "Světlý", "Tmavý" };
            Assert.Equal(1, ComboPopupLogic.FindTypeaheadMatch(cs, 0, "s"));
            Assert.Equal(2, ComboPopupLogic.FindTypeaheadMatch(cs, 0, "t"));
            Assert.Equal(0, ComboPopupLogic.FindTypeaheadMatch(cs, 2, "p"));
        }

        [Fact]
        public void NoAnimationNoLayeredNoDropShadowAnywhereInApp()
        {
            foreach (var f in UiRegressionFixtures.AppSources())
            {
                string t = File.ReadAllText(f);
                Assert.DoesNotContain("AnimateWindow", t);
                Assert.DoesNotContain("AW_BLEND", t);
                Assert.DoesNotContain("AW_SLIDE", t);
                Assert.DoesNotContain("UpdateLayeredWindow", t);
                Assert.DoesNotContain("SetLayeredWindowAttributes", t);
                Assert.DoesNotContain("Opacity", t);
                Assert.DoesNotMatch(@"ExStyle\s*\|=[^;]*WsExLayered", t);
                Assert.DoesNotMatch(@"ClassStyle\s*\|=[^;]*CsDropShadow", t);
                Assert.DoesNotContain("DropShadowEnabled = true", t);
                Assert.DoesNotContain("TopMost", t);
            }
            string combo = Repo.Read("launcher", "App", "Ui", "FlatCombo.cs");
            Assert.Contains("cp.ExStyle |= WsExNoActivate | WsExToolWindow;", combo);
            Assert.Contains("cp.ExStyle &= ~WsExLayered;", combo);
            Assert.Contains("cp.ClassStyle &= ~CsDropShadow;", combo);
            Assert.Contains("protected override bool ShowWithoutActivation => true;", combo);
            Assert.Contains("MaNoActivate", combo);
            Assert.Contains("menu.DropShadowEnabled = false;", Repo.Read("launcher", "App", "UiTheme.cs"));
        }

        [Fact]
        public void EveryDropDownMenuGoesThroughApplyMenu()
        {
            var all = UiRegressionFixtures.AppSources().Select(File.ReadAllText).ToList();
            int created = all.Sum(t => Regex.Matches(t, @"new ContextMenuStrip\(\)").Count);
            int applied = all.Sum(t => Regex.Matches(t, @"theme\.ApplyMenu\(").Count);
            Assert.True(applied >= created, $"{created} menus created, {applied} ApplyMenu calls");
            Assert.DoesNotContain("new ToolStripDropDown", string.Join("\n", all));
        }

        [Fact]
        public void KeyboardMapIsCompleteAndEscapeIsNotStolenByTheForm()
        {
            string c = Repo.Read("launcher", "App", "Ui", "FlatCombo.cs");
            foreach (var k in new[] { "Keys.Up", "Keys.Down", "Keys.Home", "Keys.End", "Keys.PageUp", "Keys.PageDown", "Keys.F4", "Keys.Escape", "Keys.Return", "Keys.Space" })
                Assert.Contains(k, c);
            Assert.Contains("if (IsPopupOpen && (key == Keys.Escape || key == Keys.Return || key == Keys.Space))", c);
            Assert.Contains("ComboPopupLogic.UpdateTypeaheadBuffer", c);
            Assert.Contains("ComboPopupLogic.NavigateWheel", c);
            Assert.Contains("AccessibleStates.Expanded", c);
            Assert.Contains("AccessibleStates.Collapsed", c);
        }
    }

    public class LightLogoOracleTests
    {
        private static BrandArtwork Big() => BrandArtwork.Parse(Repo.Read("launcher", "App", "Artwork", "logo-big.svg"));

        [Fact]
        public void FaceFillsAreTheOnlyThingsRecolouredAndAllOfThemAre()
        {
            var dark = Big();
            var light = dark.WithLightThemeFaces();
            var rd = BrandRasterizer.Rasterize(dark, 256, 3);
            var rl = BrandRasterizer.Rasterize(light, 256, 3);
            int changed = 0, same = 0, alphaDiff = 0;
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                {
                    if (rd.GetAlpha(x, y) != rl.GetAlpha(x, y)) alphaDiff++;
                    if (rd.GetAlpha(x, y) == 0) continue;
                    if (rd.GetRgb(x, y) == rl.GetRgb(x, y)) same++; else changed++;
                }
            Assert.Equal(0, alphaDiff);
            Assert.True(changed > 10000, "faces recoloured: " + changed);
            Assert.True(same > 5000, "frames/top/LEDs untouched: " + same);
        }

        [Fact]
        public void EveryChangedPixelWasDarkBeforeAndLighterWithExpectedStopsAfter()
        {
            var dark = Big();
            var light = dark.WithLightThemeFaces();
            Assert.Equal(0x193B5B, BrandArtwork.LightFaceStartRgb);
            Assert.Equal(0x4A5878, BrandArtwork.LightFaceMidRgb);
            Assert.Equal(0x35234F, BrandArtwork.LightFaceEndRgb);
            Assert.True(UiRegressionFixtures.Lum(BrandArtwork.LightFaceMidRgb) > UiRegressionFixtures.Lum(0x17223C));
            var rd = BrandRasterizer.Rasterize(dark, 256, 3);
            var rl = BrandRasterizer.Rasterize(light, 256, 3);
            int changed = 0, fringe = 0;
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                {
                    if (rd.GetAlpha(x, y) == 0 || rd.GetRgb(x, y) == rl.GetRgb(x, y)) continue;
                    changed++;
                    double darkLum = UiRegressionFixtures.Lum(rd.GetRgb(x, y));
                    if (darkLum >= 0.05) { fringe++; continue; }
                    double lightLum = UiRegressionFixtures.Lum(rl.GetRgb(x, y));
                    Assert.True(lightLum > darkLum,
                        $"Expected changed face pixel ({x},{y}) lum {lightLum:F3} > dark {darkLum:F3}");
                    // The #4A5878 midpoint has luminance about 0.098.
                    Assert.InRange(lightLum, 0.02, 0.103);
                }
            Assert.True(changed > 10000, "changed face pixels: " + changed);
            Assert.True(fringe * 20 < changed, $"fringe {fringe} of {changed}");
            Assert.True(UiRegressionFixtures.Lum(rl.GetRgb(128, 133)) > UiRegressionFixtures.Lum(rd.GetRgb(128, 133)) + 0.03);
        }

        [Fact]
        public void DarkVariantIsTheOriginalObjectAndLightDoesNotMutateIt()
        {
            var dark = Big();
            var before = BrandRasterizer.Rasterize(dark, 128, 2);
            var light = dark.WithLightThemeFaces();
            Assert.NotSame(dark, light);
            var after = BrandRasterizer.Rasterize(dark, 128, 2);
            Assert.Equal(before.Rgba, after.Rgba);
            Assert.Equal(0x193B5B, dark.GetGradient("face").Stops[0].Rgb);
            Assert.Equal(0x17223C, dark.GetGradient("face").Stops[1].Rgb);
            Assert.Equal(0x35234F, dark.GetGradient("face").Stops[2].Rgb);
            Assert.Same(dark.Shapes, light.Shapes);
            Assert.Equal(3, light.GetGradient("frame").Stops.Count);
            Assert.Equal(dark.GetGradient("frame").Stops[1].Rgb, light.GetGradient("frame").Stops[1].Rgb);
            Assert.Equal(dark.GetGradient("top").Stops[2].Rgb, light.GetGradient("top").Stops[2].Rgb);
        }

        [Fact]
        public void LightGradientKeepsGeometryAndIsIdempotent()
        {
            var d = Big();
            var f = d.GetGradient("face");
            var l1 = d.WithLightThemeFaces();
            var g = l1.GetGradient("face");
            Assert.Equal((f.X1, f.Y1, f.X2, f.Y2), (g.X1, g.Y1, g.X2, g.Y2));
            Assert.Equal(new[] { BrandArtwork.LightFaceStartRgb, BrandArtwork.LightFaceMidRgb, BrandArtwork.LightFaceEndRgb }, g.Stops.Select(s => s.Rgb).ToArray());
            Assert.Equal(new[] { 0f, 0.5f, 1f }, g.Stops.Select(s => s.Offset).ToArray());
            var l2 = l1.WithLightThemeFaces();
            Assert.Equal(BrandRasterizer.Rasterize(l1, 64, 2).Rgba, BrandRasterizer.Rasterize(l2, 64, 2).Rgba);
        }

        [Fact]
        public void SvgWithoutFaceGradientOrBrokenOnesAreReturnedUnchanged()
        {
            var ph = BrandArtwork.Parse(BrandArtwork.PlaceholderSvg);
            Assert.Same(ph, ph.WithLightThemeFaces());
            Assert.Same(ph, ph.WithReplacedGradient("face", null));
            Assert.Same(ph, ph.WithReplacedGradient(null, new BrandLinearGradient("x", 0, 0, 1, 0, new[] { new BrandGradientStop(0, 1) })));
            Assert.Same(ph, ph.WithReplacedGradient("nope", new BrandLinearGradient("nope", 0, 0, 1, 0, new[] { new BrandGradientStop(0, 1) })));
            var noGrad = BrandArtwork.Parse("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10'><rect x='1' y='1' width='8' height='8' fill='#112233'/></svg>");
            Assert.Same(noGrad, noGrad.WithLightThemeFaces());
            var one = BrandArtwork.Parse("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10'><defs><linearGradient id='face'><stop offset='0' stop-color='#000000'/></linearGradient></defs><rect x='1' y='1' width='8' height='8' fill='url(#face)'/></svg>");
            Assert.NotNull(one.WithLightThemeFaces().GetGradient("face"));
        }

        [Fact]
        public void AboutPageUsesLightVariantOnlyInLightThemeAndTrayIconsAreNotAffected()
        {
            string about = Repo.Read("launcher", "App", "Ui", "AboutPage.cs");
            Assert.Contains("lightTheme: !theme.Dark", about);
            Assert.Single(Regex.Matches(string.Join("\n", UiRegressionFixtures.AppSources().Select(File.ReadAllText)), @"lightTheme:"));
            string bi = Repo.Read("launcher", "App", "BrandIcons.cs");
            Assert.Contains("lightTheme ? BigLogoLightArtwork : BigLogoArtwork", bi);
            Assert.DoesNotContain("BigLogoLight", bi.Substring(bi.IndexOf("CreateAppIconHandle", StringComparison.Ordinal)));
        }

        [Fact]
        public void ComponentsRowsAreBackToPlainText()
        {
            string about = Repo.Read("launcher", "App", "Ui", "AboutPage.cs");
            Assert.DoesNotContain("UiIcon.Feather", about);
            Assert.DoesNotContain("UiIcon.Database", about);
            Assert.DoesNotContain("componentIcon", about);
            Assert.DoesNotContain("iconSpace", about);
            Assert.DoesNotContain("SvgIcons.Draw", about.Substring(about.IndexOf("rowRect", StringComparison.Ordinal)));
        }
    }

    public class DpiSweepLayoutOracleTests
    {
        [Fact]
        public void ConstantsIncludeSafetyMargin()
        {
            int maxBottom = Math.Max(UiLayout.ComputeSettingsContentBottom(1.0), UiLayout.ComputeAboutContentBottom(1.0, 5));
            Assert.Equal(10, UiLayout.TransientMessageBottomMarginLogical);
            Assert.True(UiLayout.BaseClientLogicalHeight >= maxBottom + UiLayout.TransientMessageLogicalHeight + UiLayout.TransientMessageBottomMarginLogical + 5);
            Assert.Equal(UiLayout.BaseClientLogicalHeight + UiLayout.NoticeBarLogicalHeight, UiLayout.ComputeRequiredClientLogicalHeight(true));
            Assert.True(UiLayout.RailButtonSizeLogical >= 28);
            Assert.Equal(16, UiLayout.RailIconSizeLogical);
            Assert.True(UiLayout.SectionGapLogical >= 4);
            Assert.True(UiLayout.SettingsRowGapLogical >= 4);
        }

        [Fact]
        public void EveryIntegerDpiFrom96To288NeverClipsAnyPage()
        {
            for (int dpi = 96; dpi <= 288; dpi++)
            {
                double s = dpi / 96.0;
                foreach (bool notice in new[] { false, true })
                {
                    int client = UiScale.Pixels(UiLayout.ComputeRequiredClientLogicalHeight(notice), s);
                    int vp = UiLayout.ComputePageViewportHeight(client, s, notice);
                    Assert.Equal(client, vp + UiScale.Pixels(UiLayout.TransientMessageLogicalHeight, s) + UiScale.Pixels(UiLayout.TransientMessageBottomMarginLogical, s) + (notice ? UiScale.Pixels(UiLayout.NoticeBarLogicalHeight, s) : 0));
                    foreach (var (name, bottom) in new[] {
                        ("settings", UiLayout.ComputeSettingsContentBottom(s)),
                        ("overview0", UiLayout.ComputeOverviewContentBottom(s, 0)),
                        ("overview1", UiLayout.ComputeOverviewContentBottom(s, 1)),
                        ("overview2", UiLayout.ComputeOverviewContentBottom(s, 2)),
                        ("about5", UiLayout.ComputeAboutContentBottom(s, 5)) })
                    {
                        Assert.True(bottom <= vp - 1, $"{name} bottom {bottom} > vp-1 {vp - 1} at dpi={dpi} notice={notice}");
                    }
                }
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(1.25)]
        [InlineData(1.5)]
        [InlineData(1.75)]
        [InlineData(2.0)]
        [InlineData(3.0)]
        public void RailIconsFitBelowTheThreeButtonsInsideTheRailAtMinimumHeight(double s)
        {
            int P(double u) => (int)Math.Round(u * s);
            int h = UiScale.Pixels(UiLayout.BaseClientLogicalHeight, s);
            int btn = P(UiLayout.RailButtonSizeLogical), gap = P(UiLayout.RailButtonGapLogical), top = P(UiLayout.RailTopPadLogical);
            int icon = P(UiLayout.RailIconSizeLogical), ig = P(UiLayout.RailIconGapLogical), bp = P(UiLayout.RailBottomPadLogical), railW = P(UiLayout.RailLogicalWidth);
            int buttonsEnd = top + 3 * (btn + gap);
            int dbY = Math.Max(buttonsEnd, h - bp - icon);
            int apY = Math.Max(buttonsEnd, dbY - ig - icon);
            Assert.True(apY >= buttonsEnd - gap, "apache icon overlaps the About button");
            Assert.True(apY + icon <= dbY, "icons overlap each other");
            Assert.True(dbY + icon <= h - bp + 1, "db icon below the bottom pad");
            int ix = Math.Max(0, (railW - 1 - icon) / 2);
            Assert.True(ix >= 0 && ix + icon < railW);
            string nav = Repo.Read("launcher", "App", "Ui", "NavRail.cs");
            Assert.Contains("int iconSz = DrawHelpers.Px(UiLayout.RailIconSizeLogical, scale);", nav);
            Assert.Contains("int iconGap = DrawHelpers.Px(UiLayout.RailIconGapLogical, scale);", nav);
            Assert.Contains("int bottomPad = DrawHelpers.Px(UiLayout.RailBottomPadLogical, scale);", nav);
        }

        [Fact]
        public void StripOrderMessageAboveNoticeAndNoticeLeavesTheRailAlone()
        {
            string lv = Repo.Read("launcher", "App", "LauncherView.cs");
            Assert.Contains("noticeBar.Bounds = new Rectangle(railW, h - noticeH, contentW, noticeH);", lv);
            Assert.Contains("UiLayout.ComputeTransientMessageBounds(railW, contentW, h, noticeH, msgH, bottomMargin);", lv);
            Assert.Contains("navRail.Bounds = new Rectangle(0, 0, railW, h);", lv);
        }
    }
}
