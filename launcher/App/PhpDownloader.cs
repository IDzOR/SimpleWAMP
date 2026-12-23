using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class PackageNotOfferedException : Exception
    {
        internal PackageNotOfferedException(string name) : base("No package is published for " + name) { }
    }

    // Connects to the internet only while a download started by the user runs.
    internal static class PhpDownloader
    {
        internal const string TestIndexVariable = "SIMPLEWAMP_TEST_COMPONENT_INDEX";

        internal static async Task InstallAsync(string folder, string branch, string index, Action<long, long> progress, LauncherLog log, CancellationToken cancel)
        {
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleWAMP");
                var installer = new ComponentInstaller(folder, client);
                var list = await installer.LoadIndexAsync(index ?? ComponentIndex.Address, cancel);
                var php = list.Newest("php", branch) ?? throw new PackageNotOfferedException("PHP " + branch);
                ComponentPackage admin = null;
                if (PhpMyAdminInstallations.NeedsOldSeries(branch) && PhpMyAdminInstallations.Select(folder, branch) == null)
                    admin = list.Newest("phpmyadmin", "4.9") ?? throw new PackageNotOfferedException("phpMyAdmin 4.9");
                long total = php.Size + (admin?.Size ?? 0), done = 0;
                // PHP comes last: when it appears, everything it needs is already there.
                if (admin != null)
                {
                    await Install(admin, "phpmyadmin-4.9");
                    done = admin.Size;
                }
                await Install(php, "php-" + branch);

                async Task Install(ComponentPackage package, string name)
                {
                    var target = await installer.InstallAsync(package, name, received => progress(done + received, total), cancel);
                    log.Write("Installed " + package.Id + " into " + Path.GetFileName(target));
                }
            }
        }

        internal static string Describe(Exception failure, Localizer text)
        {
            if (failure is PackageNotOfferedException) return text.Get("PhpNotOffered");
            if (failure is InvalidDataException) return text.Get("PhpDamaged");
            bool network = failure is HttpRequestException || failure is OperationCanceledException || (failure is IOException && failure.InnerException != null);
            return network ? text.Get("PhpOffline") : failure.Message;
        }
    }
}
