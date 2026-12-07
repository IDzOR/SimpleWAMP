using System;
using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class ServerCardLogicTests
    {
        [Theory]
        [InlineData(ServerKind.Apache, "Apache", "ToggleApache", "RestartApache", "RestartApache")]
        [InlineData(ServerKind.MariaDb, "MariaDB", "ToggleDb", "RestartMariaDb", "RestartMariaDb")]
        public void MapsServiceNamesCommandsAndLabelKeys(ServerKind kind, string name, string primary, string restartCmd, string labelKey)
        {
            Assert.Equal(name, ServerCardLogic.ServiceName(kind));
            Assert.Equal(primary, ServerCardLogic.PrimaryCommand(kind));
            Assert.Equal(restartCmd, ServerCardLogic.RestartCommand(kind));
            Assert.Equal(labelKey, ServerCardLogic.RestartLabelKey(kind));
        }

        [Theory]
        [InlineData(ServerKind.Apache, "cs", "Restartovat Apache")]
        [InlineData(ServerKind.Apache, "en", "Restart Apache")]
        [InlineData(ServerKind.MariaDb, "cs", "Restartovat MariaDB")]
        [InlineData(ServerKind.MariaDb, "en", "Restart MariaDB")]
        public void RestartLabelsAreLocalizedForBothServices(ServerKind kind, string lang, string expected)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, lang);
            Assert.Equal(expected, text.Get(ServerCardLogic.RestartLabelKey(kind)));
        }

        // Full truth table for both services: Restart button is visible ONLY when supportsRestart && !hasConflict && Running,
        // and enabled ONLY when visible && controlsEnabled.
        [Theory]
        [InlineData(ServerKind.Apache)]
        [InlineData(ServerKind.MariaDb)]
        public void RestartButtonVisibilityAndEnabledFollowExactTruthTable(ServerKind kind)
        {
            Assert.False(string.IsNullOrEmpty(ServerCardLogic.RestartCommand(kind)));
            foreach (ServerStatus status in Enum.GetValues(typeof(ServerStatus)))
            {
                foreach (bool supportsRestart in new[] { false, true })
                {
                    foreach (bool hasConflict in new[] { false, true })
                    {
                        bool expectedVisible = supportsRestart && !hasConflict && status == ServerStatus.Running;
                        Assert.Equal(expectedVisible, ServerCardLogic.CanShowRestartButton(supportsRestart, status, hasConflict));
                        foreach (bool controlsEnabled in new[] { false, true })
                        {
                            bool expectedEnabled = expectedVisible && controlsEnabled;
                            Assert.Equal(expectedEnabled, ServerCardLogic.CanEnableRestartButton(supportsRestart, status, hasConflict, controlsEnabled));
                        }
                    }
                }
            }
        }

        [Theory]
        [InlineData(1.0, 507, 80, 72)]   // 100% EN Running + Stop
        [InlineData(1.0, 507, 80, 56)]   // 100% CS Bezi + Zastavit
        [InlineData(1.25, 634, 100, 90)]
        [InlineData(1.5, 760, 120, 108)]
        [InlineData(1.75, 887, 140, 126)]
        [InlineData(2.0, 1014, 160, 144)]
        [InlineData(2.0, 960, 160, 144)] // Clamped 200% runner screen
        public void RunningCardWithRestartButtonHasNoHorizontalOverlap(double scale, int clientW, int actionW, int pillW)
        {
            int railW = UiScale.Pixels(UiLayout.RailLogicalWidth, scale);
            int padX = UiScale.Pixels(UiLayout.PagePadXLogical, scale);
            int cardW = clientW - railW - padX * 2;

            var layout = ServerCardLogic.ComputeHorizontalLayout(cardW, scale, actionW, pillW, restartVisible: true);
            Assert.False(layout.HasOverlap);
            Assert.True(layout.TextWidth >= UiScale.Pixels(80, scale), $"Text band too narrow ({layout.TextWidth}px) at scale {scale}");
            Assert.True(layout.TextLeft + layout.TextWidth <= layout.PillLeft);
            Assert.True(layout.PillLeft + layout.PillWidth <= layout.RestartLeft);
            Assert.True(layout.RestartLeft + layout.RestartWidth <= layout.ActionLeft);
            Assert.True(layout.ActionLeft + layout.ActionWidth <= cardW);
        }

        [Fact]
        public void HorizontalLayoutDetectsOverlapWhenCardIsTooNarrow()
        {
            var cramped = ServerCardLogic.ComputeHorizontalLayout(cardWidthPx: 200, scale: 1.0, actionWidthPx: 80, pillMeasuredWidthPx: 80, restartVisible: true);
            Assert.True(cramped.HasOverlap);
        }

        [Fact]
        public void OverviewAndMainWindowWireMariaDbRestartWithoutTouchingApache()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string overview = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "Ui", "OverviewPage.cs"));
            Assert.Contains("new ServerCard(ServerKind.Apache, UiIcon.Feather, supportsRestart: true)", overview);
            Assert.Contains("new ServerCard(ServerKind.MariaDb, UiIcon.Database, supportsRestart: true)", overview);
            Assert.Contains("mariaDbCard.RestartClicked += () => dispatch(ServerCardLogic.RestartCommand(ServerKind.MariaDb));", overview);

            string card = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "Ui", "ServerCard.cs"));
            Assert.Contains("var label = text.Get(restartLabelKey);", card);
            Assert.Contains("restartButton.AccessibleName = label;", card);

            string mainWindow = File.ReadAllText(Path.Combine(repoRoot, "launcher", "App", "MainWindow.cs"));
            Assert.Contains("case \"RestartMariaDb\": BeginOperation(RestartMariaDbAsync); break;", mainWindow);
            int startIdx = mainWindow.IndexOf("private async Task RestartMariaDbAsync()", StringComparison.Ordinal);
            int endIdx = mainWindow.IndexOf("private async Task StopCheckedAsync", startIdx, StringComparison.Ordinal);
            Assert.True(startIdx > 0 && endIdx > startIdx);
            string method = mainWindow.Substring(startIdx, endIdx - startIdx);
            Assert.Contains("db.RunRestartAsync", method);
            Assert.Contains("StopCheckedAsync(db)", method);
            Assert.Contains("Start(db, propagateConflict: true)", method);
            Assert.Contains("RestartingService", method);
            Assert.Contains("Applied", method);
            Assert.Contains("catch (PortConflictException", method);
            Assert.DoesNotContain("apache", method, StringComparison.OrdinalIgnoreCase);
        }
    }
}
