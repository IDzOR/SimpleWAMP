using System;
using System.IO;
using System.Linq;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PhpPageModelTests
    {
        private static readonly Localizer Text = Localizer.Load(AppContext.BaseDirectory, "cs");

        private static PhpInstallation Php(string folder, string version, PhpProblem problem = PhpProblem.None, string detail = null) =>
            new PhpInstallation(Path.Combine("components", folder), version, "php8apache2_4.dll", problem, detail);

        private static PhpPageModel Model(string active, params PhpInstallation[] installed)
        {
            var model = new PhpPageModel(() => new DateTime(2026, 12, 31));
            model.Update(installed, active, false);
            return model;
        }

        [Fact]
        public void TilesShowWhatIsActiveInstalledAndOffered()
        {
            var model = Model("8.4", Php("a", "8.4.29"), Php("b", "7.4.33"), Php("c", "5.5.38"), Php("d", "8.1.34", PhpProblem.NotThreadSafe));
            var tiles = model.Tiles().ToDictionary(tile => tile.Branch, tile => tile.State);
            Assert.Equal(14, tiles.Count);
            Assert.Equal((PhpTileState.Active, PhpTileState.Installed, PhpTileState.Installed, PhpTileState.Unusable, PhpTileState.Available),
                (tiles["8.4"], tiles["7.4"], tiles["5.5"], tiles["8.1"], tiles["8.6"]));
            Assert.Equal(5, model.Tiles().Count(tile => tile.Supported));
        }

        [Theory]
        [InlineData("2026-12-31", 5, false, "8.2")]
        [InlineData("2027-01-01", 4, true, "8.3")]
        [InlineData("2028-01-01", 3, true, "8.4")]
        public void BranchMovesAmongUnsupportedAfterItsLastDay(string day, int supported, bool warning, string oldest)
        {
            var model = new PhpPageModel(() => DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture));
            model.Update(new[] { Php("a", "8.4.29") }, "8.4", false);
            var tiles = model.Tiles();
            Assert.Equal((supported, oldest), (tiles.Count(tile => tile.Supported), tiles.Last(tile => tile.Supported).Branch));
            Assert.True(tiles.Take(supported).All(tile => tile.Supported)); // The page draws the groups in this order.
            model.Select("8.2");
            Assert.Equal((warning, warning), (model.Detail(Text).Warning, model.Detail(Text).Note == "Bez bezpečnostních oprav"));
        }

        [Fact]
        public void ActionsFollowTheSelectedVersion()
        {
            var model = Model("8.4", Php("a", "8.4.29"), Php("b", "7.4.33"), Php("c", "7.4.30"));
            Assert.Equal((PhpAction.Blocked, PhpAction.None), (model.Detail(Text).Primary, model.Detail(Text).Secondary));
            model.Select("7.4");
            Assert.Equal((PhpAction.Use, PhpAction.AskDelete), (model.Detail(Text).Primary, model.Detail(Text).Secondary));
            Assert.Equal("Starší 7.4.30 ve složce c se nepoužívá", model.Detail(Text).Note);
            model.AskDelete(true);
            Assert.Equal((PhpAction.Delete, PhpAction.Keep), (model.Detail(Text).Primary, model.Detail(Text).Secondary));
            model.Select("8.6");
            Assert.Equal(PhpAction.Download, model.Detail(Text).Primary);
            Assert.False(model.Detail(Text).Warning);
            model.Select("5.6");
            Assert.Equal("PHP 5.6 · asi 15 MB i s phpMyAdminem 4.9", model.Detail(Text).Title);
            Assert.Equal((true, "Bez bezpečnostních oprav"), (model.Detail(Text).Warning, model.Detail(Text).Note));
        }

        [Theory]
        [InlineData(0x8664, PhpProblem.None, "PHP 5.6.40 x64 · stažená")]
        [InlineData(0x14c, PhpProblem.Not64Bit, "PHP 5.6.40 x86 ve složce old nejde použít")]
        [InlineData(0, PhpProblem.None, "PHP 5.6.40 · stažená")]
        public void ArchitectureFollowsTheVersion(int machine, PhpProblem problem, string title)
        {
            var model = Model("8.4", Php("a", "8.4.29"),
                new PhpInstallation(Path.Combine("components", "old"), "5.6.40", "php5apache2_4.dll", problem, null, machine));
            model.Select("5.6");
            Assert.Equal(title, model.Detail(Text).Title);
        }

        [Fact]
        public void DownloadReportsProgressErrorAndRetry()
        {
            var model = Model("8.4", Php("a", "8.4.29"));
            model.Select("8.6");
            model.DownloadStarted("8.6");
            Assert.True(model.DownloadProgress(50, 200));
            Assert.False(model.DownloadProgress(51, 200));
            Assert.Equal((25, PhpAction.Cancel), (model.Detail(Text).Progress.Value, model.Detail(Text).Primary));
            model.Select("8.4");
            Assert.Null(model.Detail(Text).Progress);
            model.DownloadEnded("offline");
            Assert.Equal((true, "offline", PhpAction.Download), (model.Detail(Text).Error, model.Detail(Text).Note, model.Detail(Text).Primary));
        }

        [Fact]
        public void DeletedActiveBranchFallsBackAndNoPhpIsExplained()
        {
            Assert.Equal("7.4", Model("8.4", Php("b", "7.4.33")).ActiveBranch);
            var empty = Model("8.4");
            Assert.Equal(PhpAction.None, empty.Detail(Text).Primary);
            Assert.Equal("Není tu žádné použitelné PHP", empty.Detail(Text).Title);
        }
    }
}
