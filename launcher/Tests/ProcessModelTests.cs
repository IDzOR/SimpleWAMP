using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class ProcessModelTests
    {
        [Fact]
        public void InstanceNameIsStableForTheSameNormalizedFolderAndDistinctForAnotherFolder()
        {
            var names = InstanceNames.ForFolder(@"c:\My Bundle\");
            Assert.Matches(@"^Local\\SimpleWAMP\.[0-9a-f]{64}$", names.Mutex);
            Assert.Equal(names.Mutex + ".Activate", names.Activate);
            Assert.Equal(names.Mutex, InstanceNames.ForFolder("C:/MY BUNDLE").Mutex);
            Assert.NotEqual(names.Mutex, InstanceNames.ForFolder(@"C:\My Other Bundle").Mutex);
            Assert.NotEqual(names.Mutex, InstanceNames.ForFolder(@"D:\My Bundle").Mutex);
        }

        [Fact]
        public void ServerEventsUseTheOwnedParentPid()
        {
            Assert.Equal("MySQLShutdown1234", ServerEvents.Shutdown(ServerKind.MariaDb, 1234));
            Assert.Equal("ap5678_shutdown", ServerEvents.Shutdown(ServerKind.Apache, 5678));
            Assert.Equal("ap5678_restart", ServerEvents.ApacheRestart(5678));
        }

        [Theory]
        [InlineData(ServerPhase.None, false, true, ServerStatus.Stopped)]
        [InlineData(ServerPhase.None, true, true, ServerStatus.Running)]
        [InlineData(ServerPhase.None, true, false, ServerStatus.Unresponsive)]
        [InlineData(ServerPhase.Starting, true, true, ServerStatus.Starting)]
        [InlineData(ServerPhase.Stopping, false, false, ServerStatus.Stopping)]
        [InlineData(ServerPhase.Restarting, true, false, ServerStatus.Restarting)]
        public void StatusCombinesOwnProcessPortAndTransition(ServerPhase phase, bool alive, bool listening, ServerStatus expected)
        {
            Assert.Equal(expected, ServerState.Observe(phase, alive, listening));
        }
    }
}
