using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class UiFontsTests
    {
        [Fact]
        public void SelectFamilyPrefersFirstInstalledPreferenceCaseInsensitively()
        {
            var installed = new[] { "Arial", "Segoe UI", "segoe ui variable text" };
            var picked = UiFontPolicy.SelectFamily(UiFontPolicy.DefaultFamilyPreferences, installed);
            Assert.Equal("segoe ui variable text", picked);
        }

        [Fact]
        public void SelectFamilyFallsBackToSegoeUiWhenVariableMissing()
        {
            // Typical Windows Server / CI runner installed fonts without Segoe UI Variable.
            var installed = new[] { "Arial", "Consolas", "Segoe UI", "Tahoma" };
            var picked = UiFontPolicy.SelectFamily(UiFontPolicy.DefaultFamilyPreferences, installed);
            Assert.Equal("Segoe UI", picked);
        }

        [Fact]
        public void SelectFamilyFallsBackToArialWhenSegoeUiMissing()
        {
            var installed = new[] { "Times New Roman", "Arial" };
            var picked = UiFontPolicy.SelectFamily(UiFontPolicy.DefaultFamilyPreferences, installed);
            Assert.Equal("Arial", picked);
        }

        [Fact]
        public void SelectFamilyReturnsNullForDefaultFontWhenNothingMatches()
        {
            var installed = new[] { "CustomMono", "OtherFont" };
            Assert.Null(UiFontPolicy.SelectFamily(UiFontPolicy.DefaultFamilyPreferences, installed));
            Assert.Null(UiFontPolicy.SelectFamily(UiFontPolicy.DefaultFamilyPreferences, Array.Empty<string>()));
            Assert.Null(UiFontPolicy.SelectFamily(null, null));
        }

        [Fact]
        public void BuildInstalledCandidatesDeduplicatesAndPreservesFallbackOrder()
        {
            var installed = new[] { "Arial", "Segoe UI", "Custom" };
            var list = UiFontPolicy.BuildInstalledCandidates(new[] { "Missing", "Custom", "Segoe UI", "custom" }, installed);
            Assert.Equal(new[] { "Custom", "Segoe UI", "Arial" }, list);
        }

        [Theory]
        [InlineData(-10f, 1f)]
        [InlineData(0f, 1f)]
        [InlineData(0.5f, 1f)]
        [InlineData(1f, 1f)]
        [InlineData(12f, 12f)]
        [InlineData(256f, 256f)]
        [InlineData(999f, 256f)]
        public void ClampSizePxEnforcesValidBounds(float input, float expected)
        {
            Assert.Equal(expected, UiFontPolicy.ClampSizePx(input));
        }

        [Fact]
        public void ClampSizePxHandlesNaNAndInfinities()
        {
            Assert.Equal(1f, UiFontPolicy.ClampSizePx(float.NaN));
            Assert.Equal(1f, UiFontPolicy.ClampSizePx(float.NegativeInfinity));
            Assert.Equal(1f, UiFontPolicy.ClampSizePx(float.PositiveInfinity));
        }

        [Theory]
        [InlineData(12f, 1.0, 12f)]
        [InlineData(12f, 1.5, 18f)]
        [InlineData(12f, 2.0, 24f)]
        [InlineData(12f, 0.0, 12f)]
        [InlineData(12f, -1.5, 12f)]
        [InlineData(0f, 1.5, 1f)]
        [InlineData(-4f, 2.0, 1f)]
        public void ScaleSizePxGuardsNonPositiveAndInvalidScale(float basePx, double scale, float expected)
        {
            Assert.Equal(expected, UiFontPolicy.ScaleSizePx(basePx, scale));
        }

        [Fact]
        public void ScaleSizePxHandlesNaNAndInfinityScale()
        {
            Assert.Equal(12f, UiFontPolicy.ScaleSizePx(12f, double.NaN));
            Assert.Equal(12f, UiFontPolicy.ScaleSizePx(12f, double.PositiveInfinity));
            Assert.Equal(1f, UiFontPolicy.ScaleSizePx(float.NaN, 1.5));
        }
    }
}
