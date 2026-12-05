[CmdletBinding(DefaultParameterSetName = 'Package')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Package')] [string] $PackageZip,
    [Parameter(Mandatory, ParameterSetName = 'Package')] [string] $WorkDirectory,
    [Parameter(ParameterSetName = 'Package')] [string] $Readme = (Join-Path $PSScriptRoot '../README.md'),
    [Parameter(Mandatory, ParameterSetName = 'Screenshots')] [string] $ScreenshotDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($PSCmdlet.ParameterSetName -eq 'Screenshots') {
    if (@(Get-ChildItem -LiteralPath $ScreenshotDirectory -Filter '*.png' -File).Count -ne 36) {
        throw 'Expected exactly 36 PNG screenshots'
    }
    foreach ($language in 'en','cs') {
        foreach ($theme in 'light','dark') {
            foreach ($dpi in 100,150,200) {
                foreach ($page in 'general','settings','about') {
                    $png = Join-Path $ScreenshotDirectory "$page-$theme-$dpi-$language.png"
                    if (!(Test-Path -LiteralPath $png -PathType Leaf)) { throw "Missing screenshot $png" }
                }
            }
        }
    }
    Write-Host 'PASS: 36 screenshots named <page>-<theme>-<dpi>-<language>.png (en/cs)'
    exit 0
}

$PackageZip = (Resolve-Path -LiteralPath $PackageZip).Path
$packageName = [IO.Path]::GetFileNameWithoutExtension($PackageZip)
$WorkDirectory = (New-Item -ItemType Directory -Force -Path $WorkDirectory).FullName
$launchers = [Collections.Generic.List[Diagnostics.Process]]::new()
$exitSignals = [Collections.Generic.List[Threading.EventWaitHandle]]::new()

function New-Copy([string] $Scenario) {
    $destination = Join-Path $WorkDirectory $Scenario
    Expand-Archive -LiteralPath $PackageZip -DestinationPath $destination
    $folder = Join-Path $destination $packageName
    if (!(Test-Path -LiteralPath (Join-Path $folder 'SimpleWAMP.exe') -PathType Leaf)) {
        throw "Package did not contain $folder/SimpleWAMP.exe"
    }
    return $folder
}

function Get-StackProcesses([string] $Folder) {
    $paths = @('SimpleWAMP.exe', 'apache2/bin/httpd.exe', 'mysql/bin/mariadbd.exe', 'mysql/bin/mariadb.exe') |
        ForEach-Object { [IO.Path]::GetFullPath((Join-Path $Folder $_)) }
    Get-CimInstance Win32_Process -Filter "Name='SimpleWAMP.exe' OR Name='httpd.exe' OR Name='mariadbd.exe' OR Name='mariadb.exe'" |
        Where-Object { $_.ExecutablePath -and $_.ExecutablePath -in $paths }
}

function Wait-Until([string] $Description, [scriptblock] $Condition, [int] $Seconds = 60) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 250
    } while ($watch.Elapsed.TotalSeconds -lt $Seconds)
    throw "Timed out waiting for $Description"
}

function Get-LoggedWindowHandle([string] $Log, [string] $State) {
    $entry = Select-String -LiteralPath $Log -Pattern ("{0}: .*; HWND=0x([0-9A-F]+);" -f [regex]::Escape($State)) |
        Select-Object -Last 1
    if ($entry) { return [IntPtr][Convert]::ToInt64($entry.Matches[0].Groups[1].Value, 16) }
    return [IntPtr]::Zero
}

function Test-LauncherWindow([IntPtr] $Hwnd, [int] $LauncherId, [bool] $Shown) {
    [uint32] $ownerId = 0
    if ($Hwnd -eq [IntPtr]::Zero -or
        [SimpleWampCiWindow]::GetWindowThreadProcessId($Hwnd, [ref] $ownerId) -eq 0 -or
        $ownerId -ne $LauncherId) { return $false }
    if (!$Shown) { return -not [SimpleWampCiWindow]::IsWindowVisible($Hwnd) }
    return [SimpleWampCiWindow]::IsWindowVisible($Hwnd) -and -not [SimpleWampCiWindow]::IsIconic($Hwnd)
}

function Start-Launcher([string] $Folder, [string] $ExitId) {
    # The configured working directory is intentionally not the package path.
    $options = @{ FilePath = (Join-Path $Folder 'SimpleWAMP.exe'); PassThru = $true }
    if ($ExitId) { $options.ArgumentList = @('--ci-exit-event', $ExitId) }
    $proc = Start-Process @options
    $launchers.Add($proc)
    return $proc
}

function Wait-StackReady([string] $Folder, [int] $WebPort, [int] $DbPort) {
    $log = Join-Path $Folder 'logs/simplewamp.log'
    Wait-Until "both servers to become ready in $Folder" {
        if (!(Test-Path -LiteralPath $log)) { return $false }
        $text = Get-Content -LiteralPath $log -Raw
        return $text -and $text.Contains("Apache: ready on 127.0.0.1:$WebPort") -and $text.Contains("MariaDB: ready on 127.0.0.1:$DbPort")
    }
    $processes = @(Get-StackProcesses $Folder)
    if (@($processes | Where-Object Name -eq 'httpd.exe').Count -lt 2 -or
        @($processes | Where-Object Name -eq 'mariadbd.exe').Count -ne 1) {
        throw "Cannot verify the Apache parent/worker and MariaDB processes for $Folder"
    }
    Assert-HttpOk $WebPort
}

function Assert-HttpOk([int] $Port) {
    $reply = Invoke-WebRequest -Uri "http://127.0.0.1:$Port/" -NoProxy -TimeoutSec 10
    if ($reply.StatusCode -ne 200 -or $reply.Content -notmatch 'PHP Version \d+\.\d+') {
        throw "The package did not serve its PHP start page on port $Port"
    }
}

function New-Ports([int] $Count) {
    $listeners = [Collections.Generic.List[Net.Sockets.TcpListener]]::new()
    try {
        1..$Count | ForEach-Object {
            $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
            $listeners.Add($listener)
            $listener.Start()
            $listener.LocalEndpoint.Port
        }
    } finally {
        foreach ($listener in $listeners) { $listener.Stop() }
    }
}

function Set-Ports([string] $Folder, [int] $WebPort, [int] $DbPort, [switch] $StartMinimized) {
    $ini = Join-Path $Folder 'settings/simplewamp.ini'
    $lines = @('[servers]', "apache_port=$WebPort", "mariadb_port=$DbPort", '[launcher]', 'language=en', 'close_to_tray=1')
    if ($StartMinimized) { $lines += 'start_minimized=1' }
    [IO.File]::WriteAllLines($ini, $lines, [Text.UTF8Encoding]::new($false))
}

function Invoke-DatabaseDiagnostic([string] $Folder, [int] $Port) {
    Write-Host 'diagnostic: packaged MariaDB accounts and TCP authentication'
    $PSNativeCommandUseErrorActionPreference = $false
    $client = Join-Path $Folder 'mysql/bin/mariadb.exe'
    $dbArgs = @('--no-defaults', '--protocol=TCP', '--host=127.0.0.1', "--port=$Port", '--user=root',
        '--connect-timeout=5', '--batch')
    # Inspect only plugin names under auth_or, never JSON containing password hashes.
    $sql = "SELECT QUOTE(User),QUOTE(Host),JSON_UNQUOTE(JSON_EXTRACT(Priv,'$.plugin')),IFNULL(JSON_EXTRACT(Priv,'$.auth_or[*].plugin'),'none') AS alternative_plugins FROM mysql.global_priv; SHOW DATABASES;"
    $inventory = & $client @dbArgs '--password=usbw' "--execute=$sql" 2>&1
    $inventoryExit = $LASTEXITCODE
    if ($inventoryExit -eq 0) {
        $inventory | Write-Host
        $rows = ($inventory -join "`n")
        if (([regex]::Matches($rows, "(?m)^'root'\t[^\r\n]+\tmysql_native_password\tnone\s*$")).Count -ne 3 -or
            $rows -match "(?m)^'PUBLIC'\t") {
            throw 'Unexpected root authentication alternatives or PUBLIC account in the package'
        }
    }
    else { Write-Host "diagnostic: inventory failed (exit $inventoryExit)" }
    $checks = @(
        @{ Label = 'without password'; Argument = '--skip-password' },
        @{ Label = 'with wrong password'; Argument = '--password=incorrect-ci-test-password' }
    )
    $allRejected = $true
    foreach ($check in $checks) {
        $reply = & $client @dbArgs $check.Argument '--execute=SELECT CURRENT_USER()' 2>&1
        $code = $LASTEXITCODE
        $global:LASTEXITCODE = 0
        if ($code -ne 0 -and ($reply -join "`n") -match '(?m)^ERROR 1045\b') {
            Write-Host "diagnostic: TCP root $($check.Label): access denied (1045)"
        } else {
            Write-Host "diagnostic: TCP root $($check.Label): exit $code (expected access denied)"
            $allRejected = $false
        }
    }
    if ($inventoryExit -ne 0 -or !$allRejected) { throw 'Packaged MariaDB authentication diagnostic failed' }
}

function Run-SelfTest([string] $Folder, [string] $Run, [string] $RootPassword = 'usbw') {
    $out = Join-Path $Folder "logs/selftest-$Run-stdout.log"
    $err = Join-Path $Folder "logs/selftest-$Run-stderr.log"
    $proc = Start-Process -FilePath (Join-Path $Folder 'SimpleWAMP.exe') -ArgumentList '--selftest' `
        -Environment @{ SIMPLEWAMP_SELFTEST_PASSWORD = $RootPassword } `
        -RedirectStandardOutput $out -RedirectStandardError $err -PassThru
    $launchers.Add($proc)
    if (!$proc.WaitForExit(150000)) { throw "Self-test $Run timed out" }
    Assert-NoStackProcesses $Folder
    $stdout = [string](Get-Content -LiteralPath $out -Raw)
    $stderr = [string](Get-Content -LiteralPath $err -Raw)
    if ($stdout) { Write-Host $stdout }
    if ($stderr) { Write-Host $stderr }
    return @{ Code = $proc.ExitCode; Out = $stdout; Error = $stderr }
}

function Invoke-SelfTest([string] $Folder, [string] $Run, [string] $RootPassword = 'usbw', [int] $ExpectedExit = 0) {
    $result = Run-SelfTest $Folder $Run $RootPassword
    if ($result.Code -ne $ExpectedExit) { throw "Self-test $Run returned $($result.Code); expected $ExpectedExit" }
    if ($ExpectedExit -eq 0 -and !$result.Out.Contains('Self-test passed')) {
        throw "Self-test $Run did not write success to its redirected console"
    }
}

function Write-AC9Result([string] $Outcome) {
    $resultPath = Join-Path $WorkDirectory 'AC-9.txt'
    $document = Join-Path $WorkDirectory 'README.md'
    $marker = '<!-- AC9_RESULT -->'
    $source = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $Readme).Path)
    if (!$source.Contains($marker)) { throw 'README.md lacks the AC-9 result placeholder' }
    $summary = "AC-9 (Windows, ``Složka Čeština``): $Outcome"
    [IO.File]::WriteAllText($resultPath, "$summary`n")
    [IO.File]::WriteAllText($document, ($source -replace '(?m)^<!-- AC9_RESULT -->.*$', $summary))
    Write-Host $summary
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $summary }
}

function Invoke-UnicodeScenario {
    $unicode = New-Copy 'Složka Čeština'
    $ports = @(New-Ports 2)
    Set-Ports $unicode $ports[0] $ports[1]
    $advice = 'failed in a path containing non-ASCII characters. Try moving the package or document root to a folder without accents'
    $result = Run-SelfTest $unicode 'unicode'
    if ($result.Code -eq 0 -and $result.Out.Contains('Self-test passed')) {
        Write-AC9Result 'PASS – oba servery, HTTP/PHP i přihlášení do MariaDB fungovaly v tomto běhu.'
    } elseif ($result.Code -eq 1 -and $result.Error.Contains($advice)) {
        Write-AC9Result 'FAIL (omezení komponenty) – samotest selhal, spouštěč doporučil cestu bez diakritiky; viz logy.'
    } else {
        Write-AC9Result 'FAIL (chyba scénáře nebo spouštěče) – chybí úspěch či očekávaná diagnostika; viz logy.'
        throw 'Unicode scenario neither succeeded nor reported a component limitation with a useful message'
    }
    if ($result.Code -eq 0) {
        # Exercise the diagnostic even when all bundled components happen to support this path.
        Add-Content -LiteralPath (Join-Path $unicode 'settings/httpd.conf') -Value "`nSimpleWampCiInvalidDirective On"
        $ports = @(New-Ports 2)
        Set-Ports $unicode $ports[0] $ports[1]
        $negative = Run-SelfTest $unicode 'unicode-diagnostic'
        if ($negative.Code -ne 1 -or !$negative.Error.Contains("Apache $advice")) {
            throw 'Failed Apache start in a Unicode path did not provide the expected advice'
        }
        Write-Host 'PASS F-9: confirmed the Unicode-path error message with an intentionally invalid Apache template'
    }
}

function Assert-NoStackProcesses([string] $Folder) {
    Wait-Until "the launcher and every server process in $Folder to exit" { @(Get-StackProcesses $Folder).Count -eq 0 } 15
}

try {
    # AC-3/AC-11: first headless start imports free ports into a fresh ZIP copy with a space in its path.
    $self = New-Copy 'self test'
    $currentIni = Join-Path $self 'settings/simplewamp.ini'
    $legacyIni = Join-Path $self 'settings/usbwebserver.ini'
    if ((Test-Path -LiteralPath $currentIni) -or (Test-Path -LiteralPath $legacyIni)) {
        throw 'Fresh package must not contain a launcher INI'
    }
    $ports = @(New-Ports 2)
    $legacy = "[apache]`nport=$($ports[0])`n[mysql]`nport=$($ports[1])`n[algemeen]`nlang=English`n"
    [IO.File]::WriteAllText($legacyIni, $legacy, [Text.UTF8Encoding]::new($false))
    Invoke-SelfTest $self 'first'
    $imported = [IO.File]::ReadAllLines($currentIni)
    if ("apache_port=$($ports[0])" -notin $imported -or "mariadb_port=$($ports[1])" -notin $imported -or
        [IO.File]::ReadAllText($legacyIni) -cne $legacy) {
        throw 'First self-test did not persist the imported ports and preserve the original INI'
    }
    $selfLog = Join-Path $self 'logs/simplewamp.log'
    if (!(Select-String -LiteralPath $selfLog -SimpleMatch "Apache: ready on 127.0.0.1:$($ports[0])" -Quiet) -or
        !(Select-String -LiteralPath $selfLog -SimpleMatch "MariaDB: ready on 127.0.0.1:$($ports[1])" -Quiet)) {
        throw 'First self-test did not run on the imported ports'
    }
    Write-Host 'PASS AC-11: first headless run imported the original INI'
    $dbLog = Join-Path $self 'mysql/data/mysql_error.log'
    $firstLog = [IO.File]::ReadAllText($dbLog)
    if (!$firstLog.Contains('Shutdown complete')) { throw 'First run did not record a clean MariaDB shutdown' }
    if ($firstLog -match 'Starting crash recovery') { throw 'Packaged datadir required crash recovery on first start' }
    Write-Host 'PASS AC-3: packaged self-test'

    # AC-4: reuse the same datadir and only inspect log text added by the second run.
    Invoke-SelfTest $self 'second'
    $secondLog = [IO.File]::ReadAllText($dbLog)
    if (!$secondLog.StartsWith($firstLog, [StringComparison]::Ordinal)) { throw 'MariaDB log was not preserved' }
    $newLog = $secondLog.Substring($firstLog.Length)
    if (!$newLog.Contains('Shutdown complete') -or $newLog -match 'Starting crash recovery') {
        throw 'Second MariaDB run did not shut down cleanly or performed crash recovery'
    }
    Write-Host 'PASS AC-4: second MariaDB startup did not perform crash recovery'

    Invoke-UnicodeScenario

    # AC-5: kill only the launcher and observe both Apache processes and MariaDB exit.
    $abrupt = New-Copy 'abrupt launcher termination'
    $ports = @(New-Ports 2)
    Set-Ports $abrupt $ports[0] $ports[1]
    $killed = Start-Launcher $abrupt
    Wait-StackReady $abrupt $ports[0] $ports[1]
    # Use this already running fresh ZIP copy; no extra server startup is needed.
    Invoke-DatabaseDiagnostic $abrupt $ports[1]
    $killed.Kill()
    if (!$killed.WaitForExit(15000)) { throw 'Launcher did not exit after Kill()' }
    Assert-NoStackProcesses $abrupt
    Write-Host 'PASS AC-5: force-killing the launcher emptied both server jobs'

    # F-10: both invalid credentials must fail at the DB step, not at startup or HTTP.
    $invalidCredentials = @(
        @{ Run = 'wrong password'; Value = 'incorrect-ci-test-password' },
        @{ Run = 'empty password'; Value = '' }
    )
    foreach ($case in $invalidCredentials) {
        $beforeFailure = [IO.File]::ReadAllText($selfLog)
        Invoke-SelfTest $self $case.Run -RootPassword $case.Value -ExpectedExit 1
        $afterFailure = [IO.File]::ReadAllText($selfLog)
        if (!$afterFailure.StartsWith($beforeFailure, [StringComparison]::Ordinal) -or
            $afterFailure.Substring($beforeFailure.Length) -notmatch '(?m)Error: MariaDB client failed .*Check the root password\.') {
            throw "Self-test ($($case.Run)) did not log its failed MariaDB login step"
        }
        Write-Host "PASS F-10: $($case.Run) failed at MariaDB login and left no stack processes"
    }

    # AC-7: one instance per folder, plus two independent live stacks at the same time.
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class SimpleWampCiWindow
{
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hwnd);
}
'@
    $first = New-Copy 'concurrent stack A'
    $other = New-Copy 'concurrent stack B'
    $ports = @(New-Ports 4)
    Set-Ports $first $ports[0] $ports[1] -StartMinimized
    Set-Ports $other $ports[2] $ports[3]
    $exitIdA = [Guid]::NewGuid().ToString('N')
    $exitA = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitIdA")
    $exitSignals.Add($exitA)
    $a = Start-Launcher $first $exitIdA
    $activationLog = Join-Path $first 'logs/simplewamp.log'
    try {
        Wait-StackReady $first $ports[0] $ports[1]
        $hiddenHwnd = Get-LoggedWindowHandle $activationLog 'Started minimized to the tray'
        if (!(Test-LauncherWindow $hiddenHwnd $a.Id $false)) { throw 'Stack A did not start with its window hidden' }
        $duplicate = Start-Launcher $first
        if (!$duplicate.WaitForExit(15000) -or $duplicate.ExitCode -ne 0 -or $a.HasExited) { throw 'Duplicate did not exit without replacing the first launcher' }
        $same = @(Get-StackProcesses $first | Where-Object Name -eq 'SimpleWAMP.exe')
        if ($same.Count -ne 1 -or $same[0].ProcessId -ne $a.Id) { throw 'Expected exactly the original launcher' }
        # Focus can be denied on a hosted desktop. Independently query the actual HWND of the
        # original launcher: showing the window is required, receiving the event alone is not enough.
        Wait-Until 'the existing window to become visible and non-minimized' {
            $hwnd = Get-LoggedWindowHandle $activationLog 'Activation post-state'
            Test-LauncherWindow $hwnd $a.Id $true
        } 10
        Select-String -LiteralPath $activationLog -Pattern ' Activation (signal received$|UI callback entered$|post-state:)' |
            ForEach-Object { Write-Host $_.Line }
    } catch {
        Write-Host "AC-7 diagnostics for stack A (PID $($a.Id)):"
        if (Test-Path -LiteralPath $activationLog) {
            Get-Content -LiteralPath $activationLog -ErrorAction Continue | Write-Host
        } else {
            Write-Host "No launcher log at $activationLog"
        }
        throw
    }
    $exitIdB = [Guid]::NewGuid().ToString('N')
    $exitB = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitIdB")
    $exitSignals.Add($exitB)
    $b = Start-Launcher $other $exitIdB
    Wait-StackReady $other $ports[2] $ports[3]
    Assert-HttpOk $ports[0]
    $stackB = @(Get-StackProcesses $other | Sort-Object ProcessId | ForEach-Object { $_.ProcessId })
    if (!$exitA.Set() -or !$a.WaitForExit(60000) -or $a.ExitCode -ne 0) { throw 'Stack A did not close normally' }
    Assert-NoStackProcesses $first
    $aLog = [IO.File]::ReadAllText((Join-Path $first 'mysql/data/mysql_error.log'))
    if (!$aLog.Contains('Shutdown complete')) { throw 'The Exit command did not gracefully stop MariaDB in stack A' }
    $now = @(Get-StackProcesses $other | Sort-Object ProcessId | ForEach-Object { $_.ProcessId })
    if ($b.HasExited -or ($stackB -join ',') -ne ($now -join ',')) { throw 'Stopping stack A affected stack B processes' }
    Assert-HttpOk $ports[2]
    if (!$exitB.Set() -or !$b.WaitForExit(60000) -or $b.ExitCode -ne 0) { throw 'Stack B did not close normally' }
    Assert-NoStackProcesses $other
    Write-Host 'PASS AC-7: duplicate activates the first; separate folders run independently'
} finally {
    # Never kill by executable name; only these launched Process handles are ours.
    foreach ($proc in $launchers) {
        if (!$proc.HasExited) {
            $proc.Kill()
            if (!$proc.WaitForExit(15000)) { Write-Warning "Could not reap launcher PID $($proc.Id)" }
        }
        $proc.Dispose()
    }
    foreach ($signal in $exitSignals) { $signal.Dispose() }
}

exit 0
