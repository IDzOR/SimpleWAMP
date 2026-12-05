using System;
using System.Collections.Generic;
using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    // Adopted from R3a independent tester extra tests (F-06 / R-7), updated for D-R3-12.
    public class CoreEdgeCaseTests
    {
        private const string Pkg = @"C:\SimpleWAMP";

        [Fact]
        public void RestartPlanExhaustiveMatchesIndependentOracle()
        {
            int cases = 0;
            for (int mask = 0; mask < 1 << 14; mask++)
            {
                bool B(int bit) => (mask & (1 << bit)) != 0;
                bool apache = B(0), db = B(1), portA = B(2), root = B(3), portD = B(4), canReload = B(5);
                var previous = new LauncherSettings();
                var choice = new LauncherSettings
                {
                    ApachePort = portA ? 8181 : previous.ApachePort,
                    MariaDbPort = portD ? 3399 : previous.MariaDbPort,
                    RootDirectory = root ? "{path}/site" : previous.RootDirectory,
                    // none of these may influence the plan
                    Language = B(6) ? "cs" : "en", Theme = B(7) ? "dark" : "system",
                    AutoStart = B(8), OpenBrowser = B(9), StartMinimized = B(10), CloseToTray = B(11)
                };
                var plan = SettingsRestartPlan.ForSave(Pkg, previous, choice, apache, db, canReload);
                bool apacheRefresh = root || portD; // D-R3-12: MariaDB port change also reloads running Apache.
                bool stop = apache && (portA || (apacheRefresh && !canReload));
                bool reload = apache && apacheRefresh && !portA && canReload;
                bool restartDb = db && portD;
                Assert.Equal((stop, reload, restartDb), (plan.StopApache, plan.ReloadApache, plan.RestartMariaDb));
                Assert.False(plan.StopApache && plan.ReloadApache);
                cases++;
            }
            Assert.Equal(16384, cases);
        }

        [Theory]
        [InlineData("{path}/root", "C:/SimpleWAMP/root")]
        [InlineData("{path}/root", "C:/SimpleWAMP/root/")]
        [InlineData("{path}/root", @"C:\SimpleWAMP\root")]
        [InlineData("{path}/root", "c:/simplewamp/ROOT")]
        [InlineData("{path}/root", "C://SimpleWAMP//root")]
        [InlineData("root", "{path}/root")]
        public void SaveWithEquivalentRootSpellingRestartsNothing(string a, string b)
        {
            var plan = SettingsRestartPlan.ForSave(Pkg, new LauncherSettings { RootDirectory = a },
                new LauncherSettings { RootDirectory = b }, true, true, true);
            Assert.False(plan.StopApache); Assert.False(plan.ReloadApache); Assert.False(plan.RestartMariaDb);
        }

        [Fact]
        public void SaveWithStoppedApacheNeverReloadsOrStops()
        {
            var plan = SettingsRestartPlan.ForSave(Pkg, new LauncherSettings(),
                new LauncherSettings { RootDirectory = "{path}/site" }, false, true);
            Assert.False(plan.ReloadApache); Assert.False(plan.StopApache);
        }

        [Fact]
        public void ServerStateRandomSequencesKeepTheLedRules()
        {
            var rng = new Random(12345);
            for (int run = 0; run < 20000; run++)
            {
                var s = new ServerState();
                int missRun = 0, goodRun = 0; bool started = false; ServerStatus last = ServerStatus.Stopped;
                for (int step = 0; step < 40; step++)
                {
                    int kind = rng.Next(10);
                    ServerStatus result;
                    if (kind == 0) { result = s.Observe(ServerPhase.None, false, rng.Next(2) == 0); Assert.Equal(ServerStatus.Stopped, result); started = false; missRun = goodRun = 0; }
                    else if (kind == 1) { result = s.Observe((ServerPhase)rng.Next(1, 4), rng.Next(2) == 0, false); started = false; missRun = goodRun = 0; }
                    else
                    {
                        bool ok = rng.Next(4) != 0;
                        var before = last;
                        result = s.Observe(ServerPhase.None, true, ok);
                        Assert.NotEqual(ServerStatus.Stopped, result);
                        if (started)
                        {
                            if (ok) { goodRun++; missRun = 0; } else { missRun++; goodRun = 0; }
                            if (before == ServerStatus.Running && missRun < 3) Assert.Equal(ServerStatus.Running, result);
                            if (before == ServerStatus.Unresponsive && goodRun < 2) Assert.Equal(ServerStatus.Unresponsive, result);
                        }
                        else { started = true; missRun = 0; goodRun = 0; }
                    }
                    last = result;
                }
            }
        }

        [Fact]
        public void StaleMissCounterDoesNotSurviveAnExit()
        {
            var s = new ServerState();
            s.Observe(ServerPhase.None, true, true);
            s.Observe(ServerPhase.None, true, false); s.Observe(ServerPhase.None, true, false);
            s.Observe(ServerPhase.None, false, false);
            Assert.Equal(ServerStatus.Running, s.Observe(ServerPhase.None, true, true));
            Assert.Equal(ServerStatus.Running, s.Observe(ServerPhase.None, true, false));
        }

        [Fact]
        public void StaleMissCounterDoesNotSurviveATransition()
        {
            var s = new ServerState();
            s.Observe(ServerPhase.None, true, true);
            s.Observe(ServerPhase.None, true, false); s.Observe(ServerPhase.None, true, false);
            s.Observe(ServerPhase.Restarting, true, false);
            Assert.Equal(ServerStatus.Running, s.Observe(ServerPhase.None, true, true));
            Assert.Equal(ServerStatus.Running, s.Observe(ServerPhase.None, true, false));
        }

        [Fact]
        public void CurrentStatusWithoutSamples()
        {
            Assert.Equal(ServerStatus.Stopped, new ServerState().Current(ServerPhase.Restarting, false));
            Assert.Equal(ServerStatus.Unresponsive, new ServerState().Current(ServerPhase.None, true));
            Assert.Equal(ServerStatus.Stopped, new ServerState().Current(ServerPhase.None, false));
            Assert.Equal(ServerStatus.Starting, new ServerState().Current(ServerPhase.Starting, false));
            Assert.Equal(ServerStatus.Stopping, new ServerState().Current(ServerPhase.Stopping, false));
        }

        [Theory]
        [InlineData(@"C:\Müller\SimpleWAMP")]
        [InlineData(@"C:\café\SimpleWAMP")]
        [InlineData(@"C:\Ünï\SimpleWAMP")]
        [InlineData("C:\\\U0001F600\\SimpleWAMP")]
        [InlineData(@"\\server\Složka\share")]
        public void NonAsciiVariantsNeedAnAlias(string path) => Assert.True(Configuration.NeedsPhpShortPath(path));

        [Theory]
        [InlineData(@"C:\Program Files\SimpleWAMP (x)\")]
        [InlineData(@"\\server\share\SimpleWAMP")]
        [InlineData("")]
        public void AsciiVariantsDoNot(string path) => Assert.False(Configuration.NeedsPhpShortPath(path));

        [Fact]
        public void LowercaseOrMixedPhpIniDirAndTrailingSlashAreAliased()
        {
            using var pkg = new TempPackage();
            pkg.Write("settings/httpd.conf", "phpinidir \"{path}/php\"\n  PhpIniDir \"{path}/php\"\nServerRoot \"{path}/apache2\"\n");
            pkg.Write("settings/php.ini", "extension_dir=\"{path}/php/ext\"\n");
            pkg.Write("settings/my.ini", "datadir={path}/mysql/data");
            Configuration.Generate(pkg.Folder, new LauncherSettings(), phpFolder: @"C:\Links\abc\");
            var httpd = File.ReadAllText(pkg.PathFor("apache2/conf/httpd.conf"));
            Assert.Contains("phpinidir \"C:/Links/abc/php\"", httpd);
            Assert.Contains("  PhpIniDir \"C:/Links/abc/php\"", httpd);
            Assert.DoesNotContain("C:/Links/abc/apache2", httpd);
            Assert.Contains("extension_dir=\"C:/Links/abc/php/ext\"", File.ReadAllText(pkg.PathFor("php/php.ini")));
        }

        [Theory]
        [InlineData("light", null, false)]
        [InlineData("system", 1, false)]
        [InlineData("system", 0, true)]
        [InlineData("system", -1, false)]
        [InlineData("system", 2, false)]
        [InlineData("system", 0L, false)]
        [InlineData("dark", null, true)]
        [InlineData("garbage", 0, false)]
        public void ThemeEdgeCases(string mode, object value, bool dark) => Assert.Equal(dark, ThemePreference.IsDark(mode, value));

        [Fact]
        public void SelectPhpFolderSwallowsUnexpectedProviderExceptionsAndLogs()
        {
            var logs = new List<string>();
            var alias = Configuration.SelectPhpFolder(@"C:\Složka\SimpleWAMP",
                () => throw new InvalidOperationException("short boom"),
                () => @"C:\Links\ok",
                logs.Add);
            Assert.Equal(@"C:\Links\ok", alias);
            Assert.Contains(logs, line => line.Contains("short boom"));

            logs.Clear();
            var none = Configuration.SelectPhpFolder(@"C:\Složka\SimpleWAMP",
                () => throw new NullReferenceException("nre short"),
                () => throw new InvalidOperationException("junction boom"),
                logs.Add);
            Assert.Null(none);
            Assert.Equal(2, logs.Count);
        }
    }
}
