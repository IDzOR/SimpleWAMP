using System;
using System.Globalization;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    // Independent tester oracle written from the user decisions (not from the implementation).
    public class PortFeedbackModelTests
    {
        private static string Desc(int port, string exe, int? pid) => $"MSG({port},{exe},{pid})";

        private static (FieldState, string) Oracle(string raw, int saved, int other, ServerStatus st, PortProbeState ps,
            int? pid, bool owned, string overview)
        {
            if (!int.TryParse((raw ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int p) || p < 1 || p > 65535 || p == other)
                return (FieldState.Invalid, null);
            bool isSaved = p == saved;
            if (owned && pid.HasValue) return (isSaved ? FieldState.Normal : FieldState.Valid, null);
            if (isSaved && !string.IsNullOrEmpty(overview)) return (FieldState.Busy, null);
            if (isSaved && !pid.HasValue && st != ServerStatus.Stopped) return (FieldState.Normal, null);
            if (ps == PortProbeState.Occupied) return (FieldState.Busy, isSaved ? null : Desc(p, pid.HasValue ? "x.exe" : null, pid));
            return (isSaved || ps == PortProbeState.Pending ? FieldState.Normal : FieldState.Valid, null);
        }

        [Fact]
        public void DecideMatchesIndependentOracleForEveryCombination()
        {
            int n = 0;
            foreach (var raw in new[] { "8080", "8081", "3307", "0", "65536", "abc", "", " 8080 ", "+80", "-1", "08080", "65535", "1", null })
            foreach (ServerStatus st in Enum.GetValues(typeof(ServerStatus)))
            foreach (PortProbeState ps in Enum.GetValues(typeof(PortProbeState)))
            foreach (int? pid in new int?[] { null, 42 })
            foreach (bool owned in new[] { false, true })
            foreach (string ov in new string[] { null, "", "OV" })
            {
                if (!pid.HasValue && owned) continue;
                var c = new PortFieldCandidate(raw, 8080, 3307);
                var r = c.Decide(st, new PortProbeResult(ps, pid, pid.HasValue && !owned ? "x.exe" : null, owned), ov, Desc);
                var o = Oracle(raw, 8080, 3307, st, ps, pid, owned, ov);
                Assert.True(r.State == o.Item1 && r.Message == o.Item2, $"{raw}|{st}|{ps}|{pid}|{owned}|{ov}: {r.State}/{r.Message} vs {o.Item1}/{o.Item2}");
                n++;
            }
            Assert.True(n > 2000);
        }

        [Fact]
        public void InvalidBeatsBusyBeatsValidBeatsNormalPriority()
        {
            // same-as-other port that is also occupied: still Invalid, no message, even if "saved".
            var dup = new PortFieldCandidate("3307", 3307, 3307);
            var d = dup.Decide(ServerStatus.Stopped, new PortProbeResult(PortProbeState.Occupied, 9, "x.exe"), "OV", Desc);
            Assert.Equal((FieldState.Invalid, (string)null), d);
            // out-of-range occupied: Invalid
            Assert.Equal(FieldState.Invalid, new PortFieldCandidate("70000", 8080, 3307).Decide(ServerStatus.Stopped, new PortProbeResult(PortProbeState.Occupied, 9, "x.exe"), "OV", Desc).State);
            // valid free typed port: Valid; occupied typed: Busy (not Valid)
            Assert.Equal(FieldState.Valid, new PortFieldCandidate("8081", 8080, 3307).Decide(ServerStatus.Running, new PortProbeResult(PortProbeState.Free), null, Desc).State);
            Assert.Equal(FieldState.Busy, new PortFieldCandidate("8081", 8080, 3307).Decide(ServerStatus.Running, new PortProbeResult(PortProbeState.Occupied, 9, "x.exe"), null, Desc).State);
        }

        [Fact]
        public void ParsingEdgeCasesNeverThrowAndFollowAsciiDigitsOnly()
        {
            foreach (var raw in new string[] { null, "", "  ", "８０８１", "٨٠٨١", "1e3", "0x50", "99999999999", "-0", "+8081", "8 081", "8081.0", "65536", "0" })
            { var c = new PortFieldCandidate(raw, 8080, 3307); Assert.False(c.CanProbe); }
            foreach (var raw in new string[] { "8081", "\t8081\n", "65535", "00001", " 1 " })
            { var c = new PortFieldCandidate(raw, 8080, 3307); Assert.True(c.CanProbe); }
            Assert.Equal(1, new PortFieldCandidate("00001", 8080, 3307).Port);
            Assert.True(new PortFieldCandidate(" 8080", 8080, 3307).IsSaved);
        }

        [Fact]
        public void NextDelayIsExhaustivelyDefined()
        {
            foreach (var v in new[] { false, true }) foreach (var e in new[] { false, true }) foreach (var ed in new[] { false, true })
            foreach (FieldState s in Enum.GetValues(typeof(FieldState)))
            {
                int exp = (!v || !e) ? 0 : ed ? 300 : s == FieldState.Busy ? 2000 : 0;
                Assert.Equal(exp, PortFieldLogic.NextDelay(v, e, ed, s));
            }
        }

        [Fact]
        public void IsCurrentTruthTable()
        {
            Assert.True(PortFieldLogic.IsCurrent(1, "80", 1, "80"));
            Assert.False(PortFieldLogic.IsCurrent(1, "80", 2, "80"));
            Assert.False(PortFieldLogic.IsCurrent(2, "80", 1, "80"));
            Assert.False(PortFieldLogic.IsCurrent(1, "80", 1, "81"));
            Assert.False(PortFieldLogic.IsCurrent(1, "80", 2, "81"));
            Assert.False(PortFieldLogic.IsCurrent(1, "80", 1, "80 "));
        }

        [Fact]
        public void StatusLineLiveConflictPrecedenceMatrix()
        {
            TimeSpan t = TimeSpan.Zero;
            foreach (var blocker in new[] { SettingsStatusKind.Error, SettingsStatusKind.Invalid, SettingsStatusKind.Busy, SettingsStatusKind.Reverted,
                         SettingsStatusKind.Applied, SettingsStatusKind.Valid })
            {
                var sl = new StatusLine(() => t);
                sl.Show(blocker, "blocker");
                Assert.False(sl.UpdateLivePortConflict(ServerKind.Apache, "live"));
                Assert.Equal("blocker", sl.Message);
                Assert.False(sl.UpdateLivePortConflict(ServerKind.Apache, null));
                Assert.Equal("blocker", sl.Message);
            }
            var clear = new StatusLine(() => t);
            Assert.True(clear.UpdateLivePortConflict(ServerKind.Apache, "live"));
            Assert.Equal(SettingsStatusKind.PortConflict, clear.Kind);
            Assert.Equal(ServerKind.Apache, clear.ConflictService);
        }

        [Fact]
        public void StatusLineLiveConflictNeverExpiresAndIsOwned()
        {
            TimeSpan t = TimeSpan.Zero;
            var sl = new StatusLine(() => t);
            Assert.True(sl.UpdateLivePortConflict(ServerKind.Apache, "A"));
            t = TimeSpan.FromHours(3);
            Assert.Equal(SettingsStatusKind.PortConflict, sl.Kind);
            Assert.False(sl.UpdateLivePortConflict(ServerKind.MariaDb, null));          // foreign clear
            Assert.Equal("A", sl.Message);
            Assert.False(sl.UpdateLivePortConflict(ServerKind.Apache, "A"));            // same text = no change
            Assert.True(sl.UpdateLivePortConflict(ServerKind.Apache, "A2"));            // new text replaces
            Assert.True(sl.UpdateLivePortConflict(ServerKind.MariaDb, "M"));            // other service replaces (single strip)
            Assert.Equal(ServerKind.MariaDb, sl.ConflictService);
            Assert.True(sl.UpdateLivePortConflict(ServerKind.MariaDb, null));
            Assert.Equal("A2", sl.Message);
        }

        [Fact]
        public void StatusLineLiveClearDoesNotEraseAnOwnedErrorOrServiceEventsKeepLiveConflict()
        {
            TimeSpan t = TimeSpan.Zero;
            var sl = new StatusLine(() => t);
            sl.ShowPortConflict(ServerKind.Apache, "overview-start-failure");      // Error owned by Apache
            Assert.False(sl.UpdateLivePortConflict(ServerKind.Apache, null));
            Assert.Equal("overview-start-failure", sl.Message);
            sl = new StatusLine(() => t);
            sl.UpdateLivePortConflict(ServerKind.Apache, "live");
            Assert.False(sl.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, true, false));
            Assert.False(sl.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Stopped, true, false));
            Assert.Equal("live", sl.Message);
            // legacy path unchanged for non-live conflicts
            sl = new StatusLine(() => t);
            sl.ShowPortConflict(ServerKind.Apache, "old");
            Assert.True(sl.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, false, false));
            Assert.Equal(SettingsStatusKind.None, sl.Kind);
            sl = new StatusLine(() => t);
            sl.ShowPortConflict(ServerKind.MariaDb, "old");
            Assert.False(sl.OnServiceStateUpdated(ServerKind.Apache, ServerStatus.Running, false, false));
            Assert.True(sl.OnServiceStateUpdated(ServerKind.MariaDb, ServerStatus.Stopped, true, false));
        }

        [Fact]
        public void StatusLineRejectSequenceYieldsExactlyOneFinalMessage()
        {
            TimeSpan t = TimeSpan.Zero;
            var sl = new StatusLine(() => t);
            sl.UpdateLivePortConflict(ServerKind.Apache, "live");
            Assert.True(sl.UpdateLivePortConflict(ServerKind.Apache, null)); // SyncFromSettings publishes null
            Assert.True(sl.ShowApply(SettingsStatusKind.Error, "reject", sameVisit: true, conflictOwner: ServerKind.Apache));
            Assert.Equal("reject", sl.Message);
            Assert.False(sl.UpdateLivePortConflict(ServerKind.Apache, null));
            Assert.Equal("reject", sl.Message);
            // closing is terminal
            Assert.True(sl.BeginClosing("closing"));
            Assert.False(sl.UpdateLivePortConflict(ServerKind.Apache, "late"));
            Assert.False(sl.UpdateLivePortConflict(ServerKind.Apache, null));
            Assert.Equal("closing", sl.Message);
        }
    }
}
