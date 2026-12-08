using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleWamp.Core;
using Xunit;

// Selected R3c and R3b-2 tester checks, runnable without WinForms or a package outside this checkout.
namespace SimpleWamp.Tests.Tester
{
    internal static class Repo
    {
        public static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        public static string Read(params string[] path) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(path).ToArray()));
    }

    public class StatusLineOracleTests
    {
        private sealed class Model
        {
            public SettingsStatusKind Kind = SettingsStatusKind.None; public string Msg = ""; public double T0;
            public void Show(SettingsStatusKind k, string m, double now) { Kind = k; Msg = m ?? ""; T0 = now; if (k == SettingsStatusKind.None) Msg = ""; }
            public bool Persistent => Kind == SettingsStatusKind.Invalid || Kind == SettingsStatusKind.Busy;
            public SettingsStatusKind VisibleKind(double now) => Kind == SettingsStatusKind.None ? Kind : (Persistent || now < T0 + 4.0 ? Kind : SettingsStatusKind.None);
            public void Corrected(double now) { if (VisibleKind(now) == SettingsStatusKind.Invalid || VisibleKind(now) == SettingsStatusKind.Valid) Show(SettingsStatusKind.None, "", now); }
            public void Page(bool leaving, double now) { if (!(leaving && VisibleKind(now) == SettingsStatusKind.Reverted)) Show(SettingsStatusKind.None, "", now); }
        }

        [Fact]
        public void NullMessageBecomesEmptyAndNoneKindClears()
        {
            var s = new StatusLine(() => TimeSpan.Zero);
            s.Show(SettingsStatusKind.Applied, null); Assert.Equal("", s.Message);
            s.Show(SettingsStatusKind.Applied, "x"); s.Show(SettingsStatusKind.None, "ignored"); Assert.Equal("", s.Message); Assert.Equal(SettingsStatusKind.None, s.Kind);
        }

        [Fact]
        public void CorrectedOnlyClearsInvalidAndValid()
        {
            foreach (SettingsStatusKind k in Enum.GetValues(typeof(SettingsStatusKind)))
            {
                var s = new StatusLine(() => TimeSpan.Zero); s.Show(k, "m"); s.Corrected();
                bool cleared = s.Message == "" ;
                Assert.Equal(k == SettingsStatusKind.Invalid || k == SettingsStatusKind.Valid || k == SettingsStatusKind.None, cleared);
            }
        }

        [Fact]
        public void PageChangeClearsEverythingExceptRevertedWhenLeavingEditor()
        {
            foreach (SettingsStatusKind k in Enum.GetValues(typeof(SettingsStatusKind)))
                foreach (bool leaving in new[] { false, true })
                {
                    var s = new StatusLine(() => TimeSpan.Zero); s.Show(k, "m"); s.PageChanged(leaving);
                    bool kept = s.Message == "m";
                    Assert.Equal(leaving && k == SettingsStatusKind.Reverted, kept);
                }
        }

        [Fact]
        public void RevertedCarriedOverPageSwitchStillExpiresAtFourSecondsFromOriginalShow()
        {
            var now = TimeSpan.Zero; var s = new StatusLine(() => now);
            s.Show(SettingsStatusKind.Reverted, "r"); now = TimeSpan.FromSeconds(2);
            s.PageChanged(true); Assert.Equal("r", s.Message);
            now = TimeSpan.FromSeconds(3.99); Assert.Equal("r", s.Message);
            now = TimeSpan.FromSeconds(4.0); Assert.Equal("", s.Message);
        }

        [Fact]
        public void RandomisedSequenceMatchesIndependentModel()
        {
            var rnd = new Random(20261206);
            var kinds = (SettingsStatusKind[])Enum.GetValues(typeof(SettingsStatusKind));
            for (int run = 0; run < 400; run++)
            {
                double t = 0; var now = TimeSpan.Zero; var s = new StatusLine(() => now); var m = new Model();
                for (int step = 0; step < 60; step++)
                {
                    switch (rnd.Next(6))
                    {
                        case 0: case 1: { var k = kinds[rnd.Next(kinds.Length)]; s.Show(k, "x" + step); m.Show(k, "x" + step, t); break; }
                        case 2: s.Corrected(); m.Corrected(t); break;
                        case 3: { bool l = rnd.Next(2) == 0; s.PageChanged(l); m.Page(l, t); break; }
                        case 4: s.Clear(); m.Show(SettingsStatusKind.None, "", t); break;
                        default: { double dt = rnd.Next(0, 3) == 0 ? 4.0 : rnd.NextDouble() * 3; t += dt; now = TimeSpan.FromSeconds(t); break; }
                    }
                    Assert.Equal(m.VisibleKind(t), s.Kind);
                    Assert.Equal(m.VisibleKind(t) == SettingsStatusKind.None ? "" : m.Msg, s.Message);
                }
            }
        }
    }

    public class InitialBrowseFolderTests : IDisposable
    {
        private readonly string tmp, pkg;
        public InitialBrowseFolderTests()
        {
            tmp = Path.Combine(Path.GetTempPath(), "swc-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            pkg = Path.Combine(tmp, "Pack Age");
            foreach (var d in new[] { "root", "custom/inner", "mysql/data", "settings", "other/www", "sp ace/x" }) Directory.CreateDirectory(Path.Combine(pkg, d));
            Directory.CreateDirectory(Path.Combine(tmp, "ext/www"));
        }
        public void Dispose() { try { Directory.Delete(tmp, true); } catch { } }

        private string F(string input, Func<string, bool> ex = null) => WebRootValidator.InitialBrowseFolder(pkg, input, ex ?? Directory.Exists);
        private string P(params string[] parts) => Path.GetFullPath(Path.Combine(new[] { pkg }.Concat(parts).ToArray()));

        [Fact]
        public void ValidExistingRootIsUsedWithAnyTrailingSlashAndBraceExpansion()
        {
            Assert.Equal(P("custom"), F("{path}/custom"));
            Assert.Equal(P("custom"), F("{path}/custom/"));
            Assert.Equal(P("custom"), F("{path}//custom//"));
            Assert.Equal(P("custom"), F("custom"));
            Assert.Equal(P("custom", "inner"), F("{path}/custom/inner/"));
            Assert.Equal(P("sp ace", "x"), F("{path}/sp ace/x"));
            Assert.Equal(P("other", "www"), F("{path}/other/www"));
            Assert.Equal(P("custom"), F("{path}/custom/./inner/.."));
        }

        [Fact]
        public void NonExistingFolderWalksUpToNearestExistingParent()
        {
            Assert.Equal(P("custom", "inner"), F("{path}/custom/inner/missing/deeper/still"));
            Assert.Equal(P("custom"), F("{path}/custom/missing"));
            Assert.Equal(pkg, F("{path}/nothere/a/b")); // nearest existing parent of an unknown top folder is the package
        }

        [Fact]
        public void AbsoluteExternalFolderIsUsedOrItsNearestParent()
        {
            var ext = Path.Combine(tmp, "ext", "www");
            Assert.Equal(ext, F(ext)); Assert.Equal(ext, F(ext + "/")); Assert.Equal(ext, F(ext + "/nope/deeper"));
            Assert.Equal(Path.Combine(tmp, "ext"), F(Path.Combine(tmp, "ext", "zzz")));
        }

        [Fact]
        public void NothingExistsFallsBackToPackageAndNeverNullOrBrace()
        {
            var r = F("{path}/custom", _ => false); Assert.Equal(Path.GetFullPath(pkg), r);
            foreach (var s in new[] { null, "", "{path}/x", "{path}/root", "\0", new string('a', 400), "C:\\x\\y", "//srv/share/a" })
            {
                var v = F(s, _ => false);
                Assert.False(string.IsNullOrEmpty(v)); Assert.DoesNotContain("{path}", v); Assert.True(Path.IsPathRooted(v), s);
            }
        }

        [Fact]
        public void PackagePathWithTrailingSeparatorAndDotSegmentsIsNormalised()
        {
            Assert.Equal(P("root"), WebRootValidator.InitialBrowseFolder(pkg + Path.DirectorySeparatorChar, "", Directory.Exists));
            Assert.Equal(P("root"), WebRootValidator.InitialBrowseFolder(Path.Combine(pkg, "x", ".."), "", Directory.Exists));
        }

        [Fact]
        public void ResultNeverEndsWithSeparatorExceptFilesystemRoot()
        {
            foreach (var s in new[] { "{path}/custom/", "{path}/custom/missing/", "", Path.Combine(tmp, "ext", "www") + "/" })
            {
                var v = F(s); Assert.True(v == Path.GetPathRoot(v) || !(v.EndsWith("/") || v.EndsWith("\\")), v);
            }
        }

        [Fact]
        public void FunctionDoesNotTouchTheFileSystemItself()
        {
            var seen = new List<string>();
            F("{path}/custom/missing/x", p => { seen.Add(p); return false; });
            Assert.NotEmpty(seen); // only the injected predicate is used
        }
    }

    public class TrayRegressionTests
    {
        [Theory] [InlineData(16)] [InlineData(20)] [InlineData(24)] [InlineData(32)]
        public void ResourceChoiceIdleUsesNoneTemplateOthersRun(int grid)
        {
            foreach (TrayState s in Enum.GetValues(typeof(TrayState)))
                Assert.Equal(s == TrayState.Idle ? $"SimpleWamp.Artwork.tray.tray3_none_{grid}.svg" : $"SimpleWamp.Artwork.tray.tray3_run_{grid}.svg", TrayStatus.TemplateResourceName(s, grid));
        }

        [Theory]
        [InlineData(ServerStatus.Unresponsive, ServerStatus.Running)]
        [InlineData(ServerStatus.Running, ServerStatus.Unresponsive)]
        [InlineData(ServerStatus.Unresponsive, ServerStatus.Stopped)]
        [InlineData(ServerStatus.Unresponsive, ServerStatus.Unresponsive)]
        public void UnresponsiveIsPartialNotTransition(ServerStatus a, ServerStatus d)
        {
            // An alive but unresponsive process is Partial (yellow), not a transition (D-R3-3).
            Assert.Equal(TrayState.Partial, TrayStatus.Map(a, d, false, false));
        }
    }

    public class EditorAndPackageRegressionTests
    {
        [Fact]
        public void EmptyOrBraceSavedValuePassedVerbatim()
        {
            var e = InvalidFieldEdit.Decide(true, "{path}/root", "e", v => "r:" + v);
            Assert.Equal("{path}/root", e.RestoredValue); Assert.Equal("r:{path}/root", e.Message);
            var e2 = InvalidFieldEdit.Decide(true, "", "e", v => "r:" + v); Assert.Equal("", e2.RestoredValue);
        }

        [Theory] [InlineData("cs", "Neplatná hodnota – vráceno")] [InlineData("en", "Invalid value – restored")]
        public void LanguageKeyExistsAndHasSavedValuePlaceholder(string lang, string prefix)
        {
            var t = Localizer.Load(AppContext.BaseDirectory, lang);
            var msg = t.Format("InvalidValueRestored", "49982");
            Assert.StartsWith(prefix, msg); Assert.EndsWith("49982", msg);
        }
        [Fact]
        public void NoticeAndTransientMessageSitInContentAreaBesideFullHeightRail()
        {
            var s = Repo.Read("launcher", "App", "LauncherView.cs");
            Assert.Contains("navRail.Bounds = new Rectangle(0, 0, railW, h)", s);
            Assert.Contains("noticeBar.Bounds = new Rectangle(railW, h - noticeH, contentW, noticeH)", s);
            Assert.Contains("UiLayout.ComputeTransientMessageBounds(railW, contentW, h, noticeH, msgH, bottomMargin)", s);
        }

        [Fact]
        public void FlickerStylesPresentOnEveryCustomControl()
        {
            foreach (var n in new[] { "FlatCombo", "FlatButton", "FieldBox", "ToggleSwitch", "TransientMessage", "SettingsPage", "OverviewPage", "AboutPage", "ServerCard" })
            {
                var s = Repo.Read("launcher", "App", "Ui", n + ".cs");
                Assert.Contains("OptimizedDoubleBuffer", s, StringComparison.Ordinal); Assert.Contains("AllPaintingInWmPaint", s, StringComparison.Ordinal);
            }
            Assert.Contains("OnPaintBackground(PaintEventArgs e) { }", Repo.Read("launcher", "App", "Ui", "FlatCombo.cs"));
            Assert.Contains("OnPaintBackground(PaintEventArgs e) { }", Repo.Read("launcher", "App", "Ui", "FlatButton.cs"));
            Assert.Contains("0x0014", Repo.Read("launcher", "App", "Ui", "FlatCombo.cs")); // WM_ERASEBKGND suppressed on custom popup
        }

        [Fact]
        public void ToggleDoesNotRestyleControlsOrReapplyThemeOnEveryChange()
        {
            var mw = Repo.Read("launcher", "App", "MainWindow.cs");
            Assert.Contains("if (theme.Dark == updated.Dark) return;", mw);
            var sp = Repo.Read("launcher", "App", "Ui", "SettingsPage.cs");
            Assert.Contains("if (ReferenceEquals(theme, palette) && scale == uiScale && ReferenceEquals(text, localizer)) return;", sp);
            Assert.Contains("if (itemHeight != nextItemHeight) itemHeight = nextItemHeight;", Repo.Read("launcher", "App", "Ui", "FlatCombo.cs"));
        }

        [Fact]
        public void InputGuardOnlyChangesTheGateNotControlAppearance()
        {
            var page = Repo.Read("launcher", "App", "Ui", "SettingsPage.cs");
            Assert.Contains("SetInputBlocked(bool blocked) => inputBlocked = blocked;", page);
            Assert.DoesNotContain(".Enabled =", page);
            Assert.DoesNotContain(".ReadOnly =", page);
        }

        [Fact]
        public void PasswordConstantsAreSimplewEverywhereItIsDefined()
        {
            Assert.Contains("ROOT_PASSWORD = 'simplew'", Repo.Read("build", "build.py"));
            Assert.Contains("string password = \"simplew\";", Repo.Read("launcher", "App", "Program.cs"));
            Assert.Contains("'root', 'simplew'", Repo.Read("tests", "ci-mysqli.php"));
            Assert.Contains("'-psimplew'", Repo.Read("tests", "test_linux.py"));
            Assert.Contains("'root', 'simplew'", Repo.Read("tests", "test_windows_ui.ps1"));
        }

        [Fact]
        public void ReadmeAndTemplatesStateSimplew()
        {
            Assert.Contains("simplew", Repo.Read("README.md")); Assert.Contains("simplew", Repo.Read("README.cs.md"));
            Assert.Contains("simplew", Repo.Read("docs", "GUIDE.md")); Assert.Contains("simplew", Repo.Read("docs", "GUIDE.cs.md"));
            Assert.Contains("simplew", Repo.Read("build", "templates", "config.inc.php"));
            Assert.Contains("simplew", Repo.Read("build", "templates", "README-package.txt")); Assert.Contains("simplew", Repo.Read("build", "templates", "new", "README-package.txt"));
        }

    }
}
