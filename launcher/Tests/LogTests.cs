using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class LogTests
    {
        [Fact]
        public void SmallAndExactlyTenMebibyteLogsAreNotDeletedOrRotated()
        {
            using var pkg = new TempPackage();
            pkg.Write("current.log", "keep me");
            pkg.Write("current.log.1", "previous");
            var log = pkg.PathFor("current.log");
            Assert.False(LogFiles.Rotate(log));
            Assert.Equal("keep me", File.ReadAllText(log));
            using (var stream = File.OpenWrite(log)) stream.SetLength(10L * 1024 * 1024);
            Assert.False(LogFiles.Rotate(log));
            Assert.Equal(10L * 1024 * 1024, new FileInfo(log).Length);
            Assert.Equal("previous", File.ReadAllText(log + ".1"));
            Assert.False(LogFiles.Rotate(pkg.PathFor("missing.log")));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OversizeLogBecomesTheOnlyArchive(bool archiveExists)
        {
            using var pkg = new TempPackage();
            var log = pkg.PathFor("current.log");
            pkg.Write("current.log", "current\n");
            if (archiveExists) pkg.Write("current.log.1", "previous");
            using (var stream = File.OpenWrite(log)) stream.SetLength(10L * 1024 * 1024 + 1);
            Assert.True(LogFiles.Rotate(log));
            Assert.False(File.Exists(log));
            Assert.Equal(10L * 1024 * 1024 + 1, new FileInfo(log + ".1").Length);
            using var archive = File.OpenText(log + ".1");
            Assert.Equal("current", archive.ReadLine());
            Assert.Single(Directory.GetFiles(pkg.Folder));
        }

        [Theory]
        [InlineData(ServerKind.Apache, "app/logs/apache-console.log")]
        [InlineData(ServerKind.MariaDb, "app/logs/mariadb-console.log")]
        public void ServerConsoleLogIsPartOfItsServersRotation(ServerKind server, string relativePath)
        {
            using var pkg = new TempPackage();
            Assert.Equal(relativePath, LogFiles.ServerConsole(server));
            var log = pkg.PathFor(relativePath);
            pkg.Write(relativePath, "startup diagnostics");
            using (var stream = File.OpenWrite(log)) stream.SetLength(10L * 1024 * 1024);
            Assert.Empty(LogFiles.RotateServerLogs(pkg.Folder, server));
            Assert.True(File.Exists(log));

            using (var stream = File.OpenWrite(log)) stream.SetLength(10L * 1024 * 1024 + 1);
            var other = server == ServerKind.Apache ? ServerKind.MariaDb : ServerKind.Apache;
            Assert.Empty(LogFiles.RotateServerLogs(pkg.Folder, other));
            Assert.Equal(relativePath, Assert.Single(LogFiles.RotateServerLogs(pkg.Folder, server)));
            Assert.False(File.Exists(log));
            Assert.Equal(10L * 1024 * 1024 + 1, new FileInfo(log + ".1").Length);
        }

        [Fact]
        public void NewShutdownCheckCannotPassOnStaleLogText()
        {
            using var pkg = new TempPackage();
            pkg.Write("db.log", "previous Shutdown complete\n");
            var path = pkg.PathFor("db.log");
            var offset = new FileInfo(path).Length;
            File.AppendAllText(path, "ready for connections\n");
            Assert.False(LogFiles.ContainsSince(path, offset, "Shutdown complete"));
            File.AppendAllText(path, "new Shutdown complete\n");
            Assert.True(LogFiles.ContainsSince(path, offset, "Shutdown complete"));
        }
    }
}
