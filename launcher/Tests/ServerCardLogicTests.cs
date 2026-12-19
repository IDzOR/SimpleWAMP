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
            Assert.DoesNotContain("RestartingService", method);
            Assert.DoesNotContain("SetGlobalStatus(SettingsStatusKind.Busy", method);
            Assert.DoesNotContain("SetGlobalStatus(SettingsStatusKind.Applied", method);
            Assert.DoesNotContain("SetGlobalStatus(SettingsStatusKind.Error", method);
            Assert.Contains("ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.Overview, RestartFailureKind.PortConflict", method);
            Assert.Contains("ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.Overview, RestartFailureKind.Generic", method);
            Assert.Contains("catch (PortConflictException", method);
            Assert.DoesNotContain("apache", method, StringComparison.OrdinalIgnoreCase);

            // Apache Overview restart behaves identically: direct server restart with no bottom-right transient status.
            Assert.Contains("case \"RestartApache\": BeginOperation(() => apache.RestartApacheAsync(closingToken.Token)); break;", mainWindow);
            // Settings auto-apply still resolves its restart message through the shared pure policy.
            Assert.Contains("ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.SettingsApply, notice, owner.text)", mainWindow);
        }

        [Theory]
        [InlineData("en", SettingsRestartNotice.Apache)]
        [InlineData("en", SettingsRestartNotice.MariaDb)]
        [InlineData("en", SettingsRestartNotice.Both)]
        [InlineData("cs", SettingsRestartNotice.Apache)]
        [InlineData("cs", SettingsRestartNotice.MariaDb)]
        [InlineData("cs", SettingsRestartNotice.Both)]
        public void OverviewRestartNeverProducesTransientMessage(string lang, SettingsRestartNotice notice)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, lang);
            var status = ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.Overview, notice, text);
            Assert.False(status.ShowMessage);
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.Equal(string.Empty, status.Message);

            var line = new StatusLine(() => TimeSpan.Zero);
            if (status.ShowMessage) line.Show(status.Kind, status.Message);
            Assert.Equal(SettingsStatusKind.None, line.Kind);
            Assert.Empty(line.Message);
        }

        [Theory]
        [InlineData("en", SettingsRestartNotice.Apache, "Restarting Apache…")]
        [InlineData("en", SettingsRestartNotice.MariaDb, "Restarting MariaDB…")]
        [InlineData("en", SettingsRestartNotice.Both, "Restarting servers…")]
        [InlineData("cs", SettingsRestartNotice.Apache, "Restartuji Apache…")]
        [InlineData("cs", SettingsRestartNotice.MariaDb, "Restartuji MariaDB…")]
        [InlineData("cs", SettingsRestartNotice.Both, "Restartuji servery…")]
        public void SettingsApplyRestartProducesBusyTransientMessage(string lang, SettingsRestartNotice notice, string expected)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, lang);
            var status = ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.SettingsApply, notice, text);
            Assert.True(status.ShowMessage);
            Assert.Equal(SettingsStatusKind.Busy, status.Kind);
            Assert.Equal(expected, status.Message);

            var line = new StatusLine(() => TimeSpan.Zero);
            Assert.True(line.ShowApply(status.Kind, status.Message, sameVisit: true));
            Assert.Equal(SettingsStatusKind.Busy, line.Kind);
            Assert.Equal(expected, line.Message);
        }

        [Fact]
        public void SettingsApplyWithNoRestartProducesNoTransientMessage()
        {
            var text = Localizer.Load(AppContext.BaseDirectory, "cs");
            var status = ServerCardLogic.ResolveRestartTransientStatus(RestartOrigin.SettingsApply, SettingsRestartNotice.None, text);
            Assert.False(status.ShowMessage);
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.Equal(string.Empty, status.Message);
        }

        [Fact]
        public void OverviewRestartGenericFailureProducesNoBottomStripMessageMatchingApache()
        {
            var status = ServerCardLogic.ResolveRestartTransientStatus(
                RestartOrigin.Overview, RestartFailureKind.Generic, "MariaDB did not start cleanly.");
            Assert.False(status.ShowMessage);
            Assert.Equal(SettingsStatusKind.None, status.Kind);
            Assert.Equal(string.Empty, status.Message);

            var line = new StatusLine(() => TimeSpan.Zero);
            if (status.ShowMessage) line.Show(status.Kind, status.Message);
            Assert.Equal(SettingsStatusKind.None, line.Kind);
            Assert.Empty(line.Message);
        }

        [Fact]
        public void OverviewRestartPortConflictAndSettingsApplyFailuresProduceErrorMessage()
        {
            const string conflictMsg = "Port 3307 is used by pwsh.exe (PID 1234)";
            var overviewConflict = ServerCardLogic.ResolveRestartTransientStatus(
                RestartOrigin.Overview, RestartFailureKind.PortConflict, conflictMsg);
            Assert.True(overviewConflict.ShowMessage);
            Assert.Equal(SettingsStatusKind.Error, overviewConflict.Kind);
            Assert.Equal(conflictMsg, overviewConflict.Message);

            var settingsGeneric = ServerCardLogic.ResolveRestartTransientStatus(
                RestartOrigin.SettingsApply, RestartFailureKind.Generic, "MariaDB failed");
            Assert.True(settingsGeneric.ShowMessage);
            Assert.Equal(SettingsStatusKind.Error, settingsGeneric.Kind);
            Assert.Equal("MariaDB failed", settingsGeneric.Message);

            var settingsConflict = ServerCardLogic.ResolveRestartTransientStatus(
                RestartOrigin.SettingsApply, RestartFailureKind.PortConflict, conflictMsg);
            Assert.True(settingsConflict.ShowMessage);
            Assert.Equal(SettingsStatusKind.Error, settingsConflict.Kind);
            Assert.Equal(conflictMsg, settingsConflict.Message);

            var empty = ServerCardLogic.ResolveRestartTransientStatus(
                RestartOrigin.SettingsApply, RestartFailureKind.Generic, string.Empty);
            Assert.False(empty.ShowMessage);
            Assert.Equal(SettingsStatusKind.None, empty.Kind);
        }
    }
}
