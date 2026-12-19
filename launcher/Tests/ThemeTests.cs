using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class ThemeTests
    {
        [Theory]
        [InlineData("system", 0, true)]
        [InlineData("system", 1, false)]
        [InlineData("system", null, false)]
        [InlineData("system", "0", false)]
        [InlineData("light", 0, false)]
        [InlineData("dark", 1, true)]
        public void ExplicitModesOverrideWindowsAndSystemUsesOnlyDwordZero(string mode, object preference, bool dark)
        {
            Assert.Equal(dark, ThemePreference.IsDark(mode, preference));
        }
    }
}
