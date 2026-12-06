using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class TrayStatusTests
    {
        // Exhaustive truth table: 6 apache statuses x 6 db statuses x 2 apacheFailed x 2 dbFailed = 144 combinations.
        [Fact]
        public void ExhaustiveTruthTableMatchesSpecification()
        {
            var statuses = (ServerStatus[])Enum.GetValues(typeof(ServerStatus));
            Assert.Equal(6, statuses.Length);
            int checkedCases = 0;
            foreach (var apache in statuses)
            foreach (var db in statuses)
            foreach (var apacheFailed in new[] { false, true })
            foreach (var dbFailed in new[] { false, true })
            {
                checkedCases++;
                TrayState expected;
                bool ChangesState(ServerStatus status) => status is ServerStatus.Starting or ServerStatus.Stopping or ServerStatus.Restarting;
                if (ChangesState(apache) || ChangesState(db))
                    expected = TrayState.Transition;
                else if (apache == ServerStatus.Running && db == ServerStatus.Running)
                    expected = TrayState.Running;
                else if (apache is ServerStatus.Running or ServerStatus.Unresponsive
                    || db is ServerStatus.Running or ServerStatus.Unresponsive)
                    expected = TrayState.Partial;
                else if (apacheFailed || dbFailed)
                    expected = TrayState.Error;
                else
                    expected = TrayState.Idle;

                Assert.Equal(expected, TrayStatus.Map(apache, db, apacheFailed, dbFailed));
            }
            Assert.Equal(144, checkedCases);
        }

        [Theory]
        [InlineData(ServerStatus.Running, ServerStatus.Running, false, false, TrayState.Running)]
        [InlineData(ServerStatus.Running, ServerStatus.Stopped, false, false, TrayState.Partial)]
        [InlineData(ServerStatus.Stopped, ServerStatus.Running, false, false, TrayState.Partial)]
        [InlineData(ServerStatus.Running, ServerStatus.Stopped, false, true, TrayState.Partial)]
        [InlineData(ServerStatus.Stopped, ServerStatus.Running, true, false, TrayState.Partial)]
        [InlineData(ServerStatus.Stopped, ServerStatus.Stopped, true, false, TrayState.Error)]
        [InlineData(ServerStatus.Stopped, ServerStatus.Stopped, false, true, TrayState.Error)]
        [InlineData(ServerStatus.Stopped, ServerStatus.Stopped, true, true, TrayState.Error)]
        [InlineData(ServerStatus.Stopped, ServerStatus.Stopped, false, false, TrayState.Idle)]
        [InlineData(ServerStatus.Starting, ServerStatus.Stopped, true, true, TrayState.Transition)]
        [InlineData(ServerStatus.Stopped, ServerStatus.Stopping, false, false, TrayState.Transition)]
        [InlineData(ServerStatus.Restarting, ServerStatus.Running, false, false, TrayState.Transition)]
        [InlineData(ServerStatus.Running, ServerStatus.Unresponsive, false, false, TrayState.Partial)]
        public void RepresentativeStateMappings(ServerStatus apache, ServerStatus db, bool apacheFailed, bool dbFailed, TrayState expected)
        {
            Assert.Equal(expected, TrayStatus.Map(apache, db, apacheFailed, dbFailed));
        }

        [Theory]
        [InlineData(12, 16)]
        [InlineData(16, 16)]
        [InlineData(18, 20)]
        [InlineData(20, 20)]
        [InlineData(22, 24)]
        [InlineData(24, 24)]
        [InlineData(28, 32)]
        [InlineData(32, 32)]
        [InlineData(48, 32)]
        public void SelectGridSizePicksNearestPixelGrid(int requested, int expected)
        {
            Assert.Equal(expected, TrayStatus.SelectGridSize(requested));
        }

        [Theory]
        [InlineData("cs", TrayState.Running, null, "SimpleWAMP – Vše běží")]
        [InlineData("cs", TrayState.Partial, null, "SimpleWAMP – Běží jen část serverů")]
        [InlineData("cs", TrayState.Error, null, "SimpleWAMP – Chyba – nic neběží")]
        [InlineData("cs", TrayState.Idle, null, "SimpleWAMP – Vše zastaveno")]
        [InlineData("cs", TrayState.Transition, null, "SimpleWAMP – Spouští / zastavuje se…")]
        [InlineData("en", TrayState.Running, null, "SimpleWAMP – All servers running")]
        [InlineData("en", TrayState.Partial, null, "SimpleWAMP – Only some servers running")]
        [InlineData("en", TrayState.Error, null, "SimpleWAMP – Error – nothing running")]
        [InlineData("en", TrayState.Idle, null, "SimpleWAMP – All stopped")]
        [InlineData("en", TrayState.Transition, null, "SimpleWAMP – Starting / stopping…")]
        public void TooltipsMatchApprovedCzechAndEnglishCopy(string language, TrayState state, string detail, string expected)
        {
            var localizer = Localizer.Load(AppContext.BaseDirectory, language);
            var tip = TrayStatus.FormatTooltip(state, localizer, detail);
            Assert.Equal(expected, tip);
            Assert.True(tip.Length <= TrayStatus.MaxTooltipLength);
        }

        [Theory]
        [InlineData("cs", "Port 65535 používá powershell.exe (PID 2147483647)", "Chyba: Port 65535 používá powershell.exe (PID 2147483647)")]
        [InlineData("en", "Port 65535 is used by powershell.exe (PID 2147483647)", "Error: Port 65535 is used by powershell.exe (PID 2147483647)")]
        [InlineData("en", "Port 65535 is used by a-very-long-executable-name-that-does-not-fit.exe (PID 2147483647)", "Error: (PID 2147483647)")]
        public void ErrorTooltipKeepsLongPidIntact(string lang, string reason, string expected)
        {
            var tip = TrayStatus.FormatTooltip(TrayState.Error, Localizer.Load(AppContext.BaseDirectory, lang), reason);
            Assert.Equal(expected, tip);
            Assert.True(tip.Length <= TrayStatus.MaxTooltipLength);
        }

        [Fact]
        public void ErrorTooltipIncludesReasonAndClampsTo63Chars()
        {
            var cs = Localizer.Load(AppContext.BaseDirectory, "cs");
            var en = Localizer.Load(AppContext.BaseDirectory, "en");

            Assert.Equal("Chyba: Port 8080 používá httpd.exe (PID 12)",
                TrayStatus.FormatTooltip(TrayState.Error, cs, "Port 8080 používá httpd.exe (PID 12)"));
            Assert.Equal("Error: Port 8080 is used by httpd.exe",
                TrayStatus.FormatTooltip(TrayState.Error, en, "Port 8080 is used by httpd.exe"));

            var longReason = new string('x', 100);
            var clamped = TrayStatus.FormatTooltip(TrayState.Error, en, longReason);
            Assert.Equal(TrayStatus.MaxTooltipLength, clamped.Length);
            Assert.EndsWith("…", clamped);
        }
    }
}
