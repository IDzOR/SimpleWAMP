using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal static class SelfTest
    {
        internal static async Task<int> RunAsync(string folder, LauncherSettings settings, ServerController apache,
            ServerController database, LauncherLog log, string password)
        {
            log.Write("Self-test started: " + LauncherVersion.Display(typeof(SelfTest).Assembly));
            bool clean;
            try
            {
                await Task.WhenAll(apache.StartAsync(CancellationToken.None), database.StartAsync(CancellationToken.None));
                await CheckHttpAsync(folder, settings, log);
                await CheckDatabaseAsync(folder, settings.MariaDbPort, password, log);
            }
            finally
            {
                var stops = await Task.WhenAll(apache.StopAsync(), database.StopAsync());
                clean = stops[0] && stops[1] && !apache.HasProcesses && !database.HasProcesses;
                if (!clean) log.Write("Self-test: the servers did not both exit gracefully with empty jobs");
            }
            if (!clean) return 1;
            if (!LogFiles.ContainsSince(new PackageLayout(folder).At(LogFiles.MariaDbError), database.ErrorLogStart, "Shutdown complete"))
                throw new InvalidOperationException("MariaDB did not record a new 'Shutdown complete' entry.");
            log.Write("MariaDB logged shutdown; both server jobs are empty");
            if (log.WriteFailed) return 1;
            log.Write("Self-test passed");
            return log.WriteFailed ? 1 : 0;
        }

        private static async Task CheckHttpAsync(string folder, LauncherSettings settings, LauncherLog log)
        {
            string url = "http://127.0.0.1:" + settings.ApachePort.ToString(CultureInfo.InvariantCulture) + "/";
            try
            {
                using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }))
                {
                    client.Timeout = TimeSpan.FromSeconds(10);
                    using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                        if (response.StatusCode != HttpStatusCode.OK) throw new ComponentFailure("Apache/PHP", $"HTTP / returned {(int)response.StatusCode}, not 200.");
                    log.Write("HTTP / returned 200");

                    string marker = "simplewamp-" + Guid.NewGuid().ToString("N");
                    string probe = marker + ".php";
                    var path = Path.Combine(Configuration.ResolveRoot(folder, settings.RootDirectory), probe);
                    bool created = false;
                    try
                    {
                        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                        {
                            created = true;
                            using (var writer = new StreamWriter(stream, Configuration.Utf8))
                                writer.Write("<?php echo '" + marker + ":', PHP_VERSION;");
                        }
                        var reply = await client.GetStringAsync(url + probe);
                        var match = Regex.Match(reply, @"\A" + marker + @":(\d+\.\d+\.\d+[\w.\-+]*)\z", RegexOptions.CultureInvariant);
                        if (!match.Success) throw new ComponentFailure("PHP", "PHP did not execute the version probe.");
                        log.Write("PHP version " + match.Groups[1].Value);
                    }
                    finally { if (created) File.Delete(path); }
                }
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
            {
                throw new ComponentFailure("Apache/PHP", "HTTP or PHP version probe failed: " + e.Message, e);
            }
        }

        private static async Task CheckDatabaseAsync(string folder, int port, string password, LauncherLog log)
        {
            var client = new PackageLayout(folder).At(PackageLayout.Relative.MariaDbClient);
            using (var job = new ProcessJob())
            using (var process = job.StartWithEnvironment(client, Path.GetDirectoryName(client), MariaDbLogin.Environment(password),
                MariaDbLogin.Arguments(port, password.Length == 0)))
            {
                var until = DateTime.UtcNow.AddSeconds(15);
                while (!process.HasExited && DateTime.UtcNow < until) await Task.Delay(100);
                if (!process.HasExited) throw new TimeoutException("MariaDB client did not exit in time.");
                MariaDbLogin.RequireSuccess(process.ExitCode);
                if (!job.IsEmpty) throw new InvalidOperationException("MariaDB client left processes in its job.");
                log.Write("MariaDB root login and SQL query succeeded");
            }
        }
    }
}
