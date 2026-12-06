using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class StatusLineTests
    {
        [Fact]
        public void NewMessageRestartsTheFourSecondLifetime()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.Show(SettingsStatusKind.Valid, "valid");
            now += TimeSpan.FromSeconds(3);
            status.Show(SettingsStatusKind.Applied, "applied");
            now += TimeSpan.FromSeconds(3.9);
            Assert.Equal("applied", status.Message);
            now += TimeSpan.FromSeconds(0.1);
            Assert.Equal(SettingsStatusKind.None, status.Kind);
        }

        [Fact]
        public void InvalidTextOutlivesTimerAndClearsOnCorrectionOrPageChange()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.Show(SettingsStatusKind.Invalid, "invalid");
            now += TimeSpan.FromMinutes(1);
            Assert.Equal("invalid", status.Message);
            status.Corrected();
            Assert.Empty(status.Message);
            status.Show(SettingsStatusKind.Invalid, "invalid again");
            status.Clear();
            Assert.Empty(status.Message);
        }

        [Fact]
        public void BusyStaysUntilReplacedAndPageChangeClearsImmediately()
        {
            var now = TimeSpan.Zero;
            var status = new StatusLine(() => now);
            status.Show(SettingsStatusKind.Busy, "restarting");
            now += TimeSpan.FromMinutes(1);
            Assert.Equal("restarting", status.Message);
            status.Show(SettingsStatusKind.Applied, "applied");
            status.Clear();
            Assert.Empty(status.Message);
        }
    }
}
