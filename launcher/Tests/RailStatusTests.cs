using System;
using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class RailStatusTests
    {
        // Complete 24-row truth table for (ServerStatus x hasConflict x hasFailure) -> RailIconState.
        [Theory]
        // Stopped
        [InlineData(ServerStatus.Stopped, false, false, RailIconState.Stopped)]
        [InlineData(ServerStatus.Stopped, true, false, RailIconState.Warning)]
        [InlineData(ServerStatus.Stopped, false, true, RailIconState.Error)]
        [InlineData(ServerStatus.Stopped, true, true, RailIconState.Error)]
        // Running
        [InlineData(ServerStatus.Running, false, false, RailIconState.Running)]
        [InlineData(ServerStatus.Running, true, false, RailIconState.Running)]
        [InlineData(ServerStatus.Running, false, true, RailIconState.Running)]
        [InlineData(ServerStatus.Running, true, true, RailIconState.Running)]
        // Unresponsive
        [InlineData(ServerStatus.Unresponsive, false, false, RailIconState.Warning)]
        [InlineData(ServerStatus.Unresponsive, true, false, RailIconState.Warning)]
        [InlineData(ServerStatus.Unresponsive, false, true, RailIconState.Warning)]
        [InlineData(ServerStatus.Unresponsive, true, true, RailIconState.Warning)]
        // Starting
        [InlineData(ServerStatus.Starting, false, false, RailIconState.Transition)]
        [InlineData(ServerStatus.Starting, true, false, RailIconState.Transition)]
        [InlineData(ServerStatus.Starting, false, true, RailIconState.Transition)]
        [InlineData(ServerStatus.Starting, true, true, RailIconState.Transition)]
        // Stopping
        [InlineData(ServerStatus.Stopping, false, false, RailIconState.Transition)]
        [InlineData(ServerStatus.Stopping, true, false, RailIconState.Transition)]
        [InlineData(ServerStatus.Stopping, false, true, RailIconState.Transition)]
        [InlineData(ServerStatus.Stopping, true, true, RailIconState.Transition)]
        // Restarting
        [InlineData(ServerStatus.Restarting, false, false, RailIconState.Transition)]
        [InlineData(ServerStatus.Restarting, true, false, RailIconState.Transition)]
        [InlineData(ServerStatus.Restarting, false, true, RailIconState.Transition)]
        [InlineData(ServerStatus.Restarting, true, true, RailIconState.Transition)]
        public void MapMatchesFullTruthTable(ServerStatus status, bool hasConflict, bool hasFailure, RailIconState expected)
        {
            Assert.Equal(expected, RailStatus.Map(status, hasConflict, hasFailure));
        }

        [Fact]
        public void ColorRgbMatchesSpecPaletteAndStoppedUsesThemeGrey()
        {
            Assert.Equal(0x3CCB6A, RailStatus.ColorRgb(RailIconState.Running));
            Assert.Equal(0xEF4444, RailStatus.ColorRgb(RailIconState.Error));
            Assert.Equal(0xF5A800, RailStatus.ColorRgb(RailIconState.Warning));
            Assert.Equal(0x38BDF8, RailStatus.ColorRgb(RailIconState.Transition));
            Assert.Null(RailStatus.ColorRgb(RailIconState.Stopped));
        }

        [Theory]
        [InlineData("en", ServerStatus.Running, false, false, "Apache: Running")]
        [InlineData("cs", ServerStatus.Running, false, false, "Apache: Běží")]
        [InlineData("en", ServerStatus.Stopped, false, false, "Apache: Stopped")]
        [InlineData("cs", ServerStatus.Stopped, false, false, "Apache: Neběží")]
        [InlineData("en", ServerStatus.Stopped, false, true, "Apache: Error")]
        [InlineData("cs", ServerStatus.Stopped, false, true, "Apache: Chyba")]
        [InlineData("en", ServerStatus.Stopped, true, false, "Apache: Port in use")]
        [InlineData("cs", ServerStatus.Stopped, true, false, "Apache: Port obsazený")]
        [InlineData("en", ServerStatus.Stopped, true, true, "Apache: Port in use")]
        [InlineData("cs", ServerStatus.Stopped, true, true, "Apache: Port obsazený")]
        [InlineData("en", ServerStatus.Unresponsive, false, false, "Apache: Not responding")]
        public void AccessibleNameFormatsServiceAndLocalizedState(string lang, ServerStatus status, bool conflict, bool failed, string expected)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, lang);
            Assert.Equal(expected, RailStatus.FormatAccessibleName("Apache", status, conflict, failed, text));
        }

        [Fact]
        public void MainWindowReappliesWmSetIconAfterCreateHandleAndInOnShown()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string mainWindow = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "MainWindow.cs"));
            int createHandle = mainWindow.IndexOf("protected override void CreateHandle()", StringComparison.Ordinal);
            int baseCreate = mainWindow.IndexOf("base.CreateHandle();", createHandle, StringComparison.Ordinal);
            int forceInCreate = mainWindow.IndexOf("ApplyWindowIcons(QueryWindowDpi(Handle), force: true);", baseCreate, StringComparison.Ordinal);
            Assert.True(createHandle > 0 && baseCreate > createHandle && forceInCreate > baseCreate);
            int onShown = mainWindow.IndexOf("protected override void OnShown(EventArgs e)", StringComparison.Ordinal);
            int forceInShown = mainWindow.IndexOf("ApplyWindowIcons(dpi, force: true);", onShown, StringComparison.Ordinal);
            Assert.True(onShown > 0 && forceInShown > onShown);
            Assert.Contains("if (nextSmall != IntPtr.Zero) BrandIcons.DestroyIcon(nextSmall);", mainWindow, StringComparison.Ordinal);
        }

        [Fact]
        public void RailIndicatorsAreNonInteractiveAndOldStatusBarIsRemoved()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            Assert.False(File.Exists(Path.Combine(repoRoot, "launcher", "App", "Ui", "StatusBar.cs")));
            string navRail = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "Ui", "NavRail.cs"));
            Assert.Contains("ControlStyles.Selectable, false", navRail);
            Assert.Contains("TabStop = false", navRail);
            Assert.Contains("WsExTransparent = 0x00000020", navRail);
            Assert.Contains("WmNcHitTest = 0x0084", navRail);
            Assert.Contains("HtTransparent = -1", navRail);
            Assert.Contains("UiIcon.Feather", navRail);
            Assert.Contains("UiIcon.Database", navRail);
        }

        [Fact]
        public void RepaintTrackerReportsRepaintForBothIconsAcrossFakeStatusSequence()
        {
            var tracker = new RailStatusRepaintTracker(2);
            Assert.True(tracker.NeedsRepaint(0));
            Assert.True(tracker.NeedsRepaint(1));
            tracker.MarkPainted(0);
            tracker.MarkPainted(1);
            Assert.False(tracker.NeedsRepaint(0));
            Assert.False(tracker.NeedsRepaint(1));

            // Re-pushing the initial Stopped state must not spam redundant repaints.
            Assert.False(tracker.SetStatus(0, RailIconState.Stopped));
            Assert.Equal(0, tracker.GetRepaintCount(0));
            Assert.Equal(0, tracker.GetRepaintCount(1));

            var sequence = new[]
            {
                (index: 0, state: RailIconState.Warning),
                (index: 1, state: RailIconState.Warning),
                (index: 0, state: RailIconState.Error),
                (index: 1, state: RailIconState.Error),
                (index: 0, state: RailIconState.Transition),
                (index: 0, state: RailIconState.Running),
                (index: 1, state: RailIconState.Transition),
                (index: 1, state: RailIconState.Running),
                (index: 1, state: RailIconState.Stopped),
                (index: 0, state: RailIconState.Stopped)
            };

            int expectedRepaints = 0;
            foreach (var step in sequence)
            {
                Assert.True(tracker.SetStatus(step.index, step.state));
                expectedRepaints++;
                Assert.Equal(step.state, tracker.GetState(step.index));
                Assert.True(tracker.NeedsRepaint(step.index));
                Assert.True(tracker.NeedsRepaint(1 - step.index));
                Assert.Equal(expectedRepaints, tracker.GetRepaintCount(0));
                Assert.Equal(expectedRepaints, tracker.GetRepaintCount(1));

                tracker.MarkPainted(0);
                tracker.MarkPainted(1);
                Assert.False(tracker.SetStatus(step.index, step.state));
                Assert.Equal(expectedRepaints, tracker.GetRepaintCount(0));
                Assert.Equal(expectedRepaints, tracker.GetRepaintCount(1));
            }
        }

        [Fact]
        public void RepaintTrackerRepaintsBothIconsOnHandleCreationAndLayoutOrStyleChanges()
        {
            var tracker = new RailStatusRepaintTracker(2);
            // State changes before handle creation / first paint.
            Assert.True(tracker.SetStatus(0, RailIconState.Warning));
            Assert.True(tracker.SetStatus(1, RailIconState.Warning));
            tracker.MarkPainted(0);
            tracker.MarkPainted(1);

            int beforeHandle0 = tracker.GetRepaintCount(0);
            int beforeHandle1 = tracker.GetRepaintCount(1);
            tracker.InvalidateForHandleCreated();
            Assert.True(tracker.NeedsRepaint(0));
            Assert.True(tracker.NeedsRepaint(1));
            Assert.Equal(beforeHandle0 + 1, tracker.GetRepaintCount(0));
            Assert.Equal(beforeHandle1 + 1, tracker.GetRepaintCount(1));
            tracker.MarkPainted(0);
            tracker.MarkPainted(1);

            // Layout / NoticeBar height / DPI / theme update must repaint both icons even when theme object is unchanged.
            tracker.InvalidateForLayoutOrStyle();
            Assert.True(tracker.NeedsRepaint(0));
            Assert.True(tracker.NeedsRepaint(1));
            Assert.Equal(beforeHandle0 + 2, tracker.GetRepaintCount(0));
            Assert.Equal(beforeHandle1 + 2, tracker.GetRepaintCount(1));
        }

        [Fact]
        public void NavRailRepaintsBothIconsOnStatusLayoutAndParentPaint()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string navRail = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "Ui", "NavRail.cs"));
            Assert.Contains("new RailStatusRepaintTracker(2)", navRail, StringComparison.Ordinal);
            Assert.Contains("repaintTracker.SetStatus(index, state)", navRail, StringComparison.Ordinal);
            Assert.Contains("InvalidateStatusIcons(repaintNow: true)", navRail, StringComparison.Ordinal);
            Assert.Contains("repaintTracker.InvalidateForLayoutOrStyle()", navRail, StringComparison.Ordinal);
            Assert.Contains("Invalidate(true);", navRail, StringComparison.Ordinal);
            Assert.Contains("statusIcons[i].PaintInto(e.Graphics, bounds);", navRail, StringComparison.Ordinal);
            Assert.DoesNotContain("if (ReferenceEquals(theme, palette)) return;", navRail, StringComparison.Ordinal);
        }
    }
}
