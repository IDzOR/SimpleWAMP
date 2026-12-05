using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class MariaDbLoginTests
    {
        [Theory]
        [InlineData("wrong password with spaces", false)]
        [InlineData("", true)]
        public void SelfTestKeepsPasswordOutOfClientArguments(string password, bool noPassword)
        {
            var args = MariaDbLogin.Arguments(33407, noPassword);
            Assert.Equal(new[]
            {
                "--no-defaults", "--protocol=TCP", "--host=127.0.0.1", "--port=33407", "--user=root"
            }, args[..5]);
            Assert.Equal(new[] { "--connect-timeout=5", "--batch", "--execute=SELECT VERSION()" }, args[^3..]);
            Assert.Equal(noPassword, Array.Exists(args, arg => arg == "--skip-password"));
            Assert.Equal(noPassword ? 9 : 8, args.Length);
            var child = MariaDbLogin.Environment(password);
            Assert.Equal(password, child["MYSQL_PWD"]);
            Assert.Single(child);
        }

        [Fact]
        public void NonzeroClientExitFailsWithRootPasswordHint()
        {
            var failure = Assert.Throws<InvalidOperationException>(() => MariaDbLogin.RequireSuccess(1));
            Assert.Equal("MariaDB client failed (exit code 1). Check the root password.", failure.Message);
        }

        [Fact]
        public void ZeroClientExitPasses()
        {
            MariaDbLogin.RequireSuccess(0);
        }
    }
}
