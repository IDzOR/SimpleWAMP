using System.IO;
using System.Text;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class ConfigurationTests
    {
        [Fact]
        public void GenerateWritesAllThreeFilesWithCorrectPlaceholdersAndNoBom()
        {
            using var pkg = new TempPackage();
            var fixture = "\u010cesk\u00fd {path}|{port}|{rootdir}|{mysqlport}";
            string[] templates = { "httpd.conf", "my.ini", "php.ini" };
            foreach (var template in templates)
            {
                var path = pkg.PathFor("app/settings/" + template);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, fixture, new UTF8Encoding(true));
            }
            var settings = new LauncherSettings { ApachePort = 8011, MariaDbPort = 3311, RootDirectory = @"{path}\my sites\public" };
            Configuration.Generate(pkg.Folder, settings);

            var folder = pkg.Folder.Replace('\\', '/');
            foreach (var (file, port) in new[] { ("components/apache2/conf/httpd.conf", 8011), ("components/mysql/my.ini", 3311), ("components/php/php.ini", 8011) })
                Assert.Equal(Encoding.UTF8.GetBytes($"\u010cesk\u00fd {folder}|{port}|{folder}/my sites/public|3311"), File.ReadAllBytes(pkg.PathFor(file)));
        }

        [Theory]
        [InlineData(ServerKind.Apache, true, false)]
        [InlineData(ServerKind.MariaDb, false, true)]
        public void StartingOneServerRestoresOnlyItsOwnConfiguration(ServerKind kind, bool apache, bool mariaDb)
        {
            using var pkg = new TempPackage();
            foreach (var template in new[] { "httpd.conf", "my.ini", "php.ini" })
                pkg.Write("app/settings/" + template, "{port}|{mysqlport}");
            Configuration.GenerateFor(kind, pkg.Folder, new LauncherSettings { ApachePort = 8011, MariaDbPort = 3311 });
            Assert.Equal(apache, File.Exists(pkg.PathFor("components/apache2/conf/httpd.conf")));
            Assert.Equal(apache, File.Exists(pkg.PathFor("components/php/php.ini")));
            Assert.Equal(mariaDb, File.Exists(pkg.PathFor("components/mysql/my.ini")));
        }

        [Theory]
        [InlineData(@"C:\pkg\", "C:/pkg", "C:/pkg/components/apache2")]
        [InlineData("C:/pkg/", "C:/pkg", "C:/pkg/components/apache2")]
        [InlineData("C:/", "C:", "C:/components/apache2")]
        [InlineData(@"C:\", "C:", "C:/components/apache2")]
        [InlineData(@"\\srv\share\", "//srv/share", "//srv/share/components/apache2")]
        [InlineData(@"C:\moje stránky\/", "C:/moje stránky", "C:/moje stránky/components/apache2")]
        public void RenderJoinsPackagePathWithExactlyOneSeparator(string folder, string path, string apache)
        {
            Assert.Equal(path + "|" + apache,
                Configuration.Render("{path}|{path}/components/apache2", folder, new LauncherSettings(), 8080));
        }

        [Fact]
        public void RenderNormalizesWindowsPathsWithoutExpandingTokensInReplacementValues()
        {
            var rendered = Configuration.Render("{path}|{rootdir}|{port}|{mysqlport}",
                @"D:\my {port} bundle", new LauncherSettings { RootDirectory = @"E:\my sites\public" }, 8080);
            Assert.Equal("D:/my {port} bundle|E:/my sites/public|8080|3307", rendered);
        }
    }
}
