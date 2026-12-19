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
            Assert.Equal(expected, new ServerState().Observe(phase, alive, listening));
        }

        [Fact]
        public void MissesMustBeConsecutiveAndRecoveryIsDebounced()
        {
            var state = new ServerState();
            Assert.Equal(ServerStatus.Running, state.Observe(ServerPhase.None, true, true));
            foreach (bool sample in new[] { false, false, true, false, true, false, false })
                Assert.Equal(ServerStatus.Running, state.Observe(ServerPhase.None, true, sample));
            Assert.Equal(ServerStatus.Unresponsive, state.Observe(ServerPhase.None, true, false));
            foreach (bool sample in new[] { true, false, true, false, true })
                Assert.Equal(ServerStatus.Unresponsive, state.Observe(ServerPhase.None, true, sample));
            Assert.Equal(ServerStatus.Running, state.Observe(ServerPhase.None, true, true));
        }

        [Fact]
        public void ExitIsImmediateAndTransitionsDiscardOldSamples()
        {
            var state = new ServerState();
            Assert.Equal(ServerStatus.Starting, state.Observe(ServerPhase.Starting, false, false));
            Assert.Equal(ServerStatus.Running, state.Observe(ServerPhase.None, true, true));
            Assert.Equal(ServerStatus.Stopping, state.Observe(ServerPhase.Stopping, true, false));
            Assert.Equal(ServerStatus.Stopped, state.Observe(ServerPhase.None, false, true));
            Assert.Equal(ServerStatus.Starting, state.Observe(ServerPhase.Starting, true, false));
            Assert.Equal(ServerStatus.Unresponsive, state.Observe(ServerPhase.None, true, false));
            Assert.Equal(ServerStatus.Stopped, state.Observe(ServerPhase.None, false, true));
        }
    }
}
