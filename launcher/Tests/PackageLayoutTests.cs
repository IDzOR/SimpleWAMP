using System.IO;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class PackageLayoutTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void PathsPreserveSpacesAndDiacriticsWithOrWithoutTrailingSeparators(int separators)
        {
            var folder = Path.Combine(Path.GetTempPath(), "Moje složka", "Příliš žluťoučký kůň");
            var layout = new PackageLayout(folder + new string(Path.DirectorySeparatorChar, separators));
            string Expected(params string[] parts) => Path.Combine(folder, Path.Combine(parts));

            Assert.Equal(Expected("components"), layout.ComponentsDir);
            Assert.Equal(Expected("components", "apache2"), layout.ApacheDir);
            Assert.Equal(Expected("components", "php"), layout.PhpDir);
            Assert.Equal(Expected("components", "mysql"), layout.MariaDbDir);
            Assert.Equal(Expected("data", "mysql"), layout.MariaDbDataDir);
            Assert.Equal(Expected("components", "phpmyadmin"), layout.PhpMyAdminDir);
            Assert.Equal(Expected("app", "settings", "lang"), layout.LangDir);
            Assert.Equal(Expected("app", "tmp"), layout.TmpDir);
            Assert.Equal(Expected("app", "docs"), layout.DocsDir);
            Assert.Equal(Expected("app", "settings"), layout.SettingsDir);
            Assert.Equal(Expected("app", "logs"), layout.LogsDir);
            Assert.Equal(Expected("root"), layout.DefaultRoot);
        }

        [Theory]
        [InlineData("components", "components")]
        [InlineData("Components/mysql/data", "components")]
        [InlineData("COMPON~1/php/ext", "components")]
        [InlineData("components. /tmp", "components")]
        [InlineData("root/../components/lang", "components")]
        [InlineData("app", "app")]
        [InlineData("data", "data")]
        [InlineData("DATA/mysql", "data")]
        [InlineData("root/../data/mysql", "data")]
        [InlineData("app/logs/archive", "app")]
        [InlineData("app/docs", "app")]
        [InlineData("APP/settings/lang", "app")]
        public void WebRootRejectsPackageInternals(string relative, string expected)
        {
            var result = WebRootValidator.Validate(@"C:\Moje složka\Příliš žluťoučký kůň\", "{path}/" + relative);
            Assert.Equal(WebRootValidationError.ReservedPackageFolder, result.Error);
            Assert.Equal(expected, result.ReservedFolder);
        }

        [Theory]
        [InlineData("root")]
        [InlineData("root/components")]
        [InlineData("components-demo")]
        [InlineData("docs-site")]
        [InlineData("tmp")]
        public void OrdinarySiteFoldersAreNotReserved(string relative)
        {
            Assert.True(WebRootValidator.Validate(@"C:\Moje složka", "{path}/" + relative).IsValid);
        }
    }
}
