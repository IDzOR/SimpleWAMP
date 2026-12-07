using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal sealed class PortConflictException : InvalidOperationException
    {
        internal ServerKind Service { get; }
        internal int Port { get; }
        internal string OwnerName { get; }
        internal int? Pid { get; }
        internal string ShortMessage { get; }

        internal PortConflictException(ServerKind service, int port, string ownerName, int? pid, string fullMessage, string shortMessage)
            : base(fullMessage)
        {
            Service = service;
            Port = port;
            OwnerName = ownerName;
            Pid = pid;
            ShortMessage = shortMessage;
        }
    }

    internal sealed class ServerController : IDisposable
    {
        private readonly string executable;
        private readonly string folder;
        private readonly string[] arguments;
        private readonly string errorLog, consoleLog;
        private int port;
        private readonly ServerKind kind;
        private readonly ProcessJob job = new ProcessJob();
        private readonly LauncherLog log;
        private Localizer text;
        private ChildProcess process;
        private ServerPhase phase;
        private bool restarting;
        private readonly ServerState state = new ServerState();
        private int cachedConflictPort, cachedConflictPid;
        private string cachedConflictExe;
        private string latchedConflict;
        private int latchedConflictPort;
        private bool wasRunning;

        internal bool UnexpectedExit { get; private set; }

        internal ServerController(string folder, ServerKind kind, int port, Localizer text, LauncherLog log)
        {
            this.folder = folder;
            this.kind = kind;
            this.port = port;
            this.text = text;
            this.log = log;
            consoleLog = Path.Combine(folder, LogFiles.ServerConsole(kind));
            if (kind == ServerKind.Apache)
            {
                executable = Path.Combine(folder, "apache2", "bin", "httpd.exe");
                arguments = new[] { "-d", Path.Combine(folder, "apache2"), "-f", Path.Combine(folder, "apache2", "conf", "httpd.conf") };
                errorLog = Path.Combine(folder, LogFiles.ApacheError);
            }
            else
            {
                executable = Path.Combine(folder, "mysql", "bin", "mariadbd.exe");
                arguments = new[] { "--defaults-file=" + Path.Combine(folder, "mysql", "my.ini") };
                errorLog = Path.Combine(folder, LogFiles.MariaDbError);
            }
        }

        internal ServerKind Kind => kind;
        internal string Name => kind == ServerKind.Apache ? "Apache" : "MariaDB";
        internal void Reconfigure(int newPort, Localizer localizer)
        {
            if (newPort != port && HasProcesses) throw new InvalidOperationException("Stop the server before changing its port.");
            if (newPort != port)
            {
                latchedConflict = null;
                cachedConflictPort = 0;
            }
            port = newPort;
            text = localizer;
        }

        internal string DetectStoppedPortConflict()
        {
            if (HasProcesses)
            {
                latchedConflict = null;
                return null;
            }
            var pid = Ports.ListeningOwner(port);
            if (pid.HasValue)
            {
                string exe;
                if (cachedConflictPort == port && cachedConflictPid == pid.Value) exe = cachedConflictExe;
                else
                {
                    exe = Ports.ExecutableName(pid.Value);
                    cachedConflictPort = port;
                    cachedConflictPid = pid.Value;
                    cachedConflictExe = exe;
                }
                return text.PortConflictShort(port, exe, pid);
            }
            if (latchedConflict != null && latchedConflictPort == port)
            {
                if (Ports.IsAvailable(port)) latchedConflict = null;
                else return latchedConflict;
            }
            return null;
        }

        internal long ErrorLogStart { get; private set; }
        internal bool HasProcesses => !job.IsEmpty;
        private bool ParentAlive => process != null && !process.HasExited;
        // An unauthenticated connect/close to MariaDB creates aborted-connection warnings.
        // Observe its owned TCP listener without opening a connection; CI exercises SQL separately.
        private bool Ready => ParentAlive && Ports.ListeningOwner(port, job.Owns).HasValue &&
            (kind == ServerKind.MariaDb || Ports.Probe(port));

        internal ServerStatus Status() => restarting ? ServerStatus.Restarting : state.Current(phase, ParentAlive);

        internal async Task RunRestartAsync(Func<Task> stopAndStart)
        {
            restarting = true;
            try { await stopAndStart(); }
            finally { restarting = false; }
        }

        internal void SampleStatus()
        {
            bool alive = ParentAlive;
            if (phase == ServerPhase.None && wasRunning && !alive)
            {
                wasRunning = false;
                UnexpectedExit = true;
                log.Write($"{Name}: exited unexpectedly");
            }
            bool ready = phase == ServerPhase.None && Ready;
            state.Observe(phase, alive, ready);
        }

        internal void RotateLogs()
        {
            try
            {
                foreach (var name in LogFiles.RotateServerLogs(folder, kind)) log.Write("Rotated " + name);
            }
            catch (Exception e) when (Configuration.IsIoError(e))
            {
                throw Configuration.FileError(folder, e);
            }
        }

        internal async Task StartAsync(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (HasProcesses) return;
            if (!Ports.IsAvailable(port))
            {
                var pid = Ports.ListeningOwner(port);
                var exe = pid.HasValue ? Ports.ExecutableName(pid.Value) : null;
                var shortMessage = text.PortConflictShort(port, exe, pid);
                latchedConflict = shortMessage;
                latchedConflictPort = port;
                throw new PortConflictException(kind, port, exe, pid, text.PortConflict(port, exe, pid), shortMessage);
            }
            latchedConflict = null;
            UnexpectedExit = false;
            wasRunning = false;
            RotateLogs();
            ErrorLogStart = LogFiles.Length(errorLog);
            phase = ServerPhase.Starting;
            state.Observe(phase, false, false);
            try
            {
                process?.Dispose();
                process = null;
                process = job.StartWithConsoleLog(executable, Path.GetDirectoryName(executable), consoleLog, arguments);
                log.Write($"{Name}: started PID {process.Id}, port {port}");
                var wait = Stopwatch.StartNew();
                while (wait.Elapsed < TimeSpan.FromSeconds(45))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (process.HasExited)
                        throw new ComponentFailure(Name, text.Format("ServerExited", Name, process.ExitCode));
                    if (Ready)
                    {
                        wasRunning = true;
                        state.Observe(ServerPhase.None, true, true);
                        log.Write($"{Name}: ready on 127.0.0.1:{port}");
                        return;
                    }
                    await Task.Delay(150, cancel);
                }
                throw new ComponentFailure(Name, text.Format("StartTimeout", Name));
            }
            catch
            {
                // Even a partially started server gets the graceful stop path.
                await StopAsync();
                throw;
            }
            finally { phase = ServerPhase.None; }
        }

        internal async Task<bool> StopAsync()
        {
            wasRunning = false;
            UnexpectedExit = false;
            if (!HasProcesses)
            {
                ReleaseProcess();
                return true;
            }
            phase = ServerPhase.Stopping;
            state.Observe(phase, ParentAlive, false);
            try
            {
                var wait = Stopwatch.StartNew();
                var timeout = TimeSpan.FromSeconds(kind == ServerKind.Apache ? 15 : 30);
                bool signaled = false, eventError = false;
                while (wait.Elapsed < timeout)
                {
                    if (job.IsEmpty)
                    {
                        bool clean = signaled && process != null && process.Wait(1000) && process.ExitCode == 0;
                        log.Write($"{Name}: {(clean ? "stopped gracefully" : "exited without a confirmed graceful stop")}");
                        return clean;
                    }
                    if (!signaled && !eventError && ParentAlive)
                    {
                        var name = ServerEvents.Shutdown(kind, process.Id);
                        try
                        {
                            signaled = Signal(name);
                            if (signaled) log.Write($"{Name}: signaled {name}");
                        }
                        catch (Exception e) when (e is UnauthorizedAccessException || e is IOException || e is Win32Exception)
                        {
                            eventError = true;
                            log.Write($"{Name}: cannot signal shutdown: {e.Message}");
                        }
                    }
                    await Task.Delay(100);
                }
                if (!job.IsEmpty)
                {
                    log.Write($"{Name}: graceful stop timed out after {timeout.TotalSeconds:0} seconds; killing owned job");
                    job.Terminate();
                    var reap = Stopwatch.StartNew();
                    while (!job.IsEmpty && reap.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(100);
                    if (!job.IsEmpty) throw new InvalidOperationException($"{Name}: job did not become empty after termination.");
                    return false;
                }
                bool stopped = signaled && process != null && process.Wait(1000) && process.ExitCode == 0;
                log.Write($"{Name}: {(stopped ? "stopped gracefully" : "exited without a confirmed graceful stop")}");
                return stopped;
            }
            finally
            {
                phase = ServerPhase.None;
                if (job.IsEmpty) ReleaseProcess();
            }
        }

        internal async Task RestartApacheAsync(CancellationToken cancel)
        {
            if (kind != ServerKind.Apache || !Ready) throw new InvalidOperationException(text.Get("RestartFailed"));
            phase = ServerPhase.Restarting;
            state.Observe(phase, ParentAlive, false);
            try
            {
                var previous = job.ProcessIds();
                var name = ServerEvents.ApacheRestart(process.Id);
                if (!Signal(name)) throw new InvalidOperationException(text.Get("RestartFailed"));
                log.Write($"{Name}: signaled {name}");
                var wait = Stopwatch.StartNew();
                while (ParentAlive && wait.Elapsed < TimeSpan.FromSeconds(45))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (Ready && job.ProcessIds().Any(pid => !previous.Contains(pid)))
                    {
                        state.Observe(ServerPhase.None, true, true);
                        log.Write("Apache: restarted with a new worker");
                        return;
                    }
                    await Task.Delay(150, cancel);
                }
                throw new InvalidOperationException(text.Get("RestartFailed"));
            }
            finally { phase = ServerPhase.None; }
        }

        private static bool Signal(string name)
        {
            if (!EventWaitHandle.TryOpenExisting(name, System.Security.AccessControl.EventWaitHandleRights.Modify, out var signal))
                return false;
            using (signal)
            {
                if (!signal.Set()) throw Native.Error("SetEvent");
                return true;
            }
        }

        private void ReleaseProcess()
        {
            process?.Dispose();
            process = null;
        }

        public void Dispose()
        {
            job.Dispose();
            ReleaseProcess();
        }
    }
}
