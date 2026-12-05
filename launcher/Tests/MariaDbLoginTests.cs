using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class MariaDbLoginTests
    {
        [Theory]
        [InlineData("wrong password with spaces", "--password=wrong password with spaces")]
        [InlineData("", "--skip-password")]
        public void SelfTestUsesExactlyTheSuppliedCredentialOverTcp(string password, string credentialOption)
        {
            Assert.Equal(new[]
            {
                "--no-defaults", "--protocol=TCP", "--host=127.0.0.1", "--port=33407", "--user=root",
                credentialOption, "--connect-timeout=5", "--batch", "--execute=SELECT VERSION()"
            }, MariaDbLogin.Arguments(33407, password));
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
