using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PhpMyAdminSecretTests
    {
        private const string Secret = "app/settings/phpmyadmin.secret";

        [Fact]
        public void EachPackageGetsItsOwnKeyAndKeepsIt()
        {
            using var first = new TempPackage();
            using var second = new TempPackage();
            foreach (var package in new[] { first, second })
            {
                package.Write("app/settings/php.ini", "");
                Assert.True(PhpMyAdminSecret.Ensure(package.Folder));
            }
            var key = File.ReadAllBytes(first.PathFor(Secret));
            Assert.Equal(32, key.Length);
            Assert.NotEqual(key, File.ReadAllBytes(second.PathFor(Secret)));

            Assert.False(PhpMyAdminSecret.Ensure(first.Folder));
            Assert.Equal(key, File.ReadAllBytes(first.PathFor(Secret)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("too short")]
        public void AnUnusableKeyIsReplaced(string content)
        {
            using var package = new TempPackage();
            package.Write(Secret, content);
            Assert.True(PhpMyAdminSecret.Ensure(package.Folder));
            Assert.Equal(32, File.ReadAllText(package.PathFor(Secret)).Length);
        }
    }
}
