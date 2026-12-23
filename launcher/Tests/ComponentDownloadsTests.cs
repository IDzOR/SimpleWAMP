using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class ComponentDownloadsTests
    {
        private sealed class Server : HttpMessageHandler
        {
            internal byte[] Body;
            internal HttpStatusCode Status = HttpStatusCode.OK;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
                Task.FromResult(new HttpResponseMessage(Status) { Content = new ByteArrayContent(Body) });
        }

        private static byte[] Zip(params string[] names)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                foreach (var name in names)
                    using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) if (!name.EndsWith('/')) writer.Write(name);
            return stream.ToArray();
        }

        private static ComponentPackage Package(byte[] body) => new ComponentPackage
        {
            Id = "php-8.6.1-1", Url = "https://example.invalid/php.zip", Size = body.Length, Sha256 = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant()
        };

        private static void NothingLeft(TempPackage pkg, params string[] components)
        {
            Assert.Empty(Directory.GetFileSystemEntries(pkg.PathFor("app/tmp")));
            Assert.Equal(components, Directory.Exists(pkg.PathFor("components"))
                ? Directory.GetDirectories(pkg.PathFor("components")).Select(Path.GetFileName).OrderBy(name => name) : Enumerable.Empty<string>());
        }

        [Fact]
        public async Task CompletePackageGetsAFreeFolderAndLeavesOthersAlone()
        {
            using var pkg = new TempPackage();
            pkg.Write("components/php-8.6/mine.txt", "keep");
            var body = Zip("components/", "components/php/", "components/php/php.exe", "components/php/ext/php_curl.dll");
            long last = 0;
            var folder = await new ComponentInstaller(pkg.Folder, new HttpClient(new Server { Body = body }))
                .InstallAsync(Package(body), "php-8.6", value => last = value, CancellationToken.None);
            Assert.Equal(pkg.PathFor("components/php-8.6-2"), folder);
            Assert.True(File.Exists(Path.Combine(folder, "ext", "php_curl.dll")));
            Assert.Equal("keep", File.ReadAllText(pkg.PathFor("components/php-8.6/mine.txt")));
            Assert.Equal(body.Length, last);
            NothingLeft(pkg, "php-8.6", "php-8.6-2");
        }

        [Theory]
        [InlineData("components/php/../../evil.txt")]
        [InlineData("components/php/C:evil.txt")]
        [InlineData("components/php/..\\evil.txt")]
        [InlineData("root/index.php")]
        [InlineData("components/apache2/bin/httpd.exe")]
        public async Task UnexpectedPathsAreRefused(string name)
        {
            using var pkg = new TempPackage();
            var body = Zip("components/php/php.exe", name);
            await Assert.ThrowsAsync<InvalidDataException>(() => new ComponentInstaller(pkg.Folder, new HttpClient(new Server { Body = body }))
                .InstallAsync(Package(body), "php-8.6", null, CancellationToken.None));
            NothingLeft(pkg);
        }

        [Fact]
        public async Task DamagedShortFailedAndCancelledDownloadsChangeNothing()
        {
            using var pkg = new TempPackage();
            var body = Zip("components/php/php.exe");
            var package = Package(body);
            var server = new Server { Body = (byte[])body.Clone() };
            var installer = new ComponentInstaller(pkg.Folder, new HttpClient(server));
            Task Install(CancellationToken cancel = default) => installer.InstallAsync(package, "php-8.6", null, cancel);
            server.Body[^1] ^= 1;
            await Assert.ThrowsAsync<InvalidDataException>(() => Install());
            server.Body = body.Take(body.Length - 5).ToArray();
            await Assert.ThrowsAsync<InvalidDataException>(() => Install());
            server.Body = body.Concat(new byte[9]).ToArray();
            await Assert.ThrowsAsync<InvalidDataException>(() => Install());
            server.Status = HttpStatusCode.NotFound;
            await Assert.ThrowsAsync<HttpRequestException>(() => Install());
            server.Status = HttpStatusCode.OK;
            server.Body = body;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Install(new CancellationToken(true)));
            NothingLeft(pkg);
        }

        [Fact]
        public void IndexGivesTheNewestPackageOfABranch()
        {
            string Item(string version, int revision) => "{\"id\":\"php-" + version + "-" + revision + "\",\"component\":\"php\",\"branch\":\"8.6\",\"version\":\"" + version
                + "\",\"revision\":" + revision + ",\"eol\":null,\"requires\":{\"apache\":\"2.4\"},\"sha256\":\"" + new string('a', 64) + "\",\"size\":5,\"url\":\"https://x\"}";
            var index = ComponentIndex.Parse(Encoding.UTF8.GetBytes("{\"schema\":1,\"packages\":[" + Item("8.6.9", 3) + "," + Item("8.6.10", 1) + "," + Item("8.6.10", 2) + "],\"tested\":[]}"));
            Assert.Equal("php-8.6.10-2", index.Newest("php", "8.6").Id);
            Assert.Null(index.Newest("php", "8.5"));
            Assert.Throws<InvalidDataException>(() => ComponentIndex.Parse(Encoding.UTF8.GetBytes("<html>")));
            Assert.Throws<InvalidDataException>(() => ComponentIndex.Parse(Encoding.UTF8.GetBytes("{\"schema\":2,\"packages\":[]}")));
        }
    }
}
