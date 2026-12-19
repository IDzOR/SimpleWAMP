using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class LauncherVersionTests
    {
        [Fact]
        public void DisplayUsesOnlyTheThreePartAssemblyVersion()
        {
            Assert.Equal("SimpleWAMP 2.7.13", LauncherVersion.Display(new Version(2, 7, 13, 0)));
        }
    }
}
