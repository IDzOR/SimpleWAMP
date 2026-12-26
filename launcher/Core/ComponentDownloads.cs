using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleWamp.Core
{
    [DataContract]
    public sealed class ComponentPackage
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "component")] public string Component { get; set; }
        [DataMember(Name = "branch")] public string Branch { get; set; }
        [DataMember(Name = "version")] public string Version { get; set; }
        [DataMember(Name = "revision")] public int Revision { get; set; }
        [DataMember(Name = "sha256")] public string Sha256 { get; set; }
        [DataMember(Name = "size")] public long Size { get; set; }
        [DataMember(Name = "url")] public string Url { get; set; }
    }

    [DataContract]
    public sealed class ComponentIndex
    {
        public const string Address = "https://raw.githubusercontent.com/IDzOR/SimpleWAMP-components/main/components.json";

        [DataMember(Name = "schema")] public int Schema { get; set; }
        [DataMember(Name = "packages")] public ComponentPackage[] Packages { get; set; }

        public static ComponentIndex Parse(byte[] json)
        {
            ComponentIndex index;
            try
            {
                using (var stream = new MemoryStream(json))
                    index = (ComponentIndex)new DataContractJsonSerializer(typeof(ComponentIndex)).ReadObject(stream);
            }
            catch (SerializationException e) { throw new InvalidDataException("The component list is damaged.", e); }
            if (index?.Schema != 1 || index.Packages == null) throw new InvalidDataException("The component list has an unknown format.");
            return index;
        }

        public ComponentPackage Newest(string component, string branch) => Packages
            .Where(item => item.Component == component && item.Branch == branch && item.Url != null && item.Sha256?.Length == 64 && item.Size > 0)
            .OrderByDescending(item => item.Version, Comparer<string>.Create(ComponentVersions.CompareVersions))
            .ThenByDescending(item => item.Revision).FirstOrDefault();
    }

    // Downloads one package, checks it and only then puts a complete folder into components.
    public sealed class ComponentInstaller
    {
        private readonly PackageLayout layout;
        private readonly HttpClient client;

        public ComponentInstaller(string packageFolder, HttpClient client)
        {
            layout = new PackageLayout(packageFolder);
            this.client = client;
        }

        public async Task<ComponentIndex> LoadIndexAsync(string address, CancellationToken cancel)
        {
            using (var response = await client.GetAsync(address, cancel).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return ComponentIndex.Parse(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
            }
        }

        // Returns the created folder. An existing folder is never touched; the new one then gets a free name.
        public async Task<string> InstallAsync(ComponentPackage package, string folderName, Action<long> received, CancellationToken cancel)
        {
            var work = layout.At(PackageLayout.Relative.Tmp + "/download-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                var archive = Path.Combine(work, "package.zip");
                await DownloadAsync(package, archive, received, cancel).ConfigureAwait(false);
                var content = await Task.Run(() => Extract(archive, Path.Combine(work, "content"), cancel), cancel).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                Directory.CreateDirectory(layout.ComponentsDir);
                var target = FreeFolder(folderName);
                Directory.Move(content, target);
                return target;
            }
            finally
            {
                try { Directory.Delete(work, true); }
                catch (Exception e) when (Configuration.IsIoError(e)) { /* app/tmp is cleaned at the next start. */ }
            }
        }

        // Renames first: when any file is in use, that fails as a whole and the folder stays complete.
        public static void Remove(string packageFolder, string componentFolder)
        {
            var layout = new PackageLayout(packageFolder);
            Directory.CreateDirectory(layout.TmpDir);
            var target = Path.Combine(layout.TmpDir, "delete-" + Guid.NewGuid().ToString("N"));
            Directory.Move(componentFolder, target);
            RemoveLeftovers(packageFolder);
        }

        public static void RemoveLeftovers(string packageFolder)
        {
            foreach (var folder in PhpInstallations.Folders(new PackageLayout(packageFolder).TmpDir)
                .Where(path => Path.GetFileName(path).StartsWith("download-", StringComparison.Ordinal) || Path.GetFileName(path).StartsWith("delete-", StringComparison.Ordinal)))
                try { Directory.Delete(folder, true); }
                catch (Exception e) when (Configuration.IsIoError(e)) { }
        }

        private async Task DownloadAsync(ComponentPackage package, string path, Action<long> received, CancellationToken cancel)
        {
            using (var response = await client.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using (var hash = SHA256.Create())
                using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    int read;
                    while ((read = await ReadAsync(source, buffer, cancel).ConfigureAwait(false)) > 0)
                    {
                        total += read;
                        if (total > package.Size) break;
                        hash.TransformBlock(buffer, 0, read, null, 0);
                        target.Write(buffer, 0, read);
                        received?.Invoke(total);
                    }
                    hash.TransformFinalBlock(buffer, 0, 0);
                    var actual = BitConverter.ToString(hash.Hash).Replace("-", string.Empty);
                    if (total != package.Size || !string.Equals(actual, package.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The downloaded file " + package.Id + " does not match its checksum.");
                }
            }
        }

        // A dropped connection can leave a read pending forever, so every read has its own limit.
        private static async Task<int> ReadAsync(Stream source, byte[] buffer, CancellationToken cancel)
        {
            var read = source.ReadAsync(buffer, 0, buffer.Length, cancel);
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(30), stop.Token)).ConfigureAwait(false) != read)
                {
                    _ = read.ContinueWith(task => task.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    cancel.ThrowIfCancellationRequested();
                    throw new HttpRequestException("The connection stopped responding.");
                }
                stop.Cancel();
                return await read.ConfigureAwait(false);
            }
        }

        // Packages hold components/<folder>/...; anything else is refused.
        private static string Extract(string archive, string target, CancellationToken cancel)
        {
            string root = null;
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var entry in zip.Entries)
                {
                    cancel.ThrowIfCancellationRequested();
                    var parts = entry.FullName.Split('/');
                    if (parts.Length < 3 || parts[0] != PackageLayout.Relative.Components || parts[1].Length == 0 || (root != null && parts[1] != root)
                        || parts.Any(part => part == "." || part == ".." || part.IndexOfAny(new[] { '\\', ':' }) >= 0))
                    {
                        if (entry.FullName == PackageLayout.Relative.Components + "/") continue;
                        throw new InvalidDataException("Unexpected path in the package: " + entry.FullName);
                    }
                    root = parts[1];
                    var path = Path.Combine(new[] { target }.Concat(parts.Skip(2)).ToArray());
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) { Directory.CreateDirectory(path); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    entry.ExtractToFile(path);
                }
            }
            return root == null ? throw new InvalidDataException("The package is empty.") : target;
        }

        private string FreeFolder(string name)
        {
            for (int number = 1; ; number++)
            {
                var path = Path.Combine(layout.ComponentsDir, number == 1 ? name : name + "-" + number);
                if (!Directory.Exists(path) && !File.Exists(path)) return path;
            }
        }
    }

    // Branches offered on the PHP page. Exact versions come from the online list when the user downloads one.
    public sealed class PhpOffer
    {
        private PhpOffer(string branch, string supportedUntil, double megabytes)
        {
            Branch = branch;
            SupportedUntil = supportedUntil;
            Megabytes = megabytes;
        }

        public string Branch { get; }
        public string SupportedUntil { get; } // yyyy-MM-dd, the last day with security fixes; null when it was over before this release
        public double Megabytes { get; }
        // Compared with the calendar, so a branch moves among the unsupported ones without a new release.
        public bool SupportedOn(DateTime day) => SupportedUntil != null &&
            day.Date <= DateTime.ParseExact(SupportedUntil, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        public static IReadOnlyList<PhpOffer> All { get; } = new[]
        {
            new PhpOffer("8.6", "2030-12-31", 21),
            new PhpOffer("8.5", "2029-12-31", 19),
            new PhpOffer("8.4", "2028-12-31", 18),
            new PhpOffer("8.3", "2027-12-31", 17),
            new PhpOffer("8.2", "2026-12-31", 16),
            new PhpOffer("8.1", null, 14),
            new PhpOffer("8.0", null, 10),
            new PhpOffer("7.4", null, 10),
            new PhpOffer("7.3", null, 10),
            new PhpOffer("7.2", null, 10),
            new PhpOffer("7.1", null, 9),
            new PhpOffer("7.0", null, 9),
            new PhpOffer("5.6", null, 9)
        };
    }
}
