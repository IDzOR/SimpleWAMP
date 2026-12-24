# Fast real-window smoke test: launch SimpleWAMP.exe, wait for First render, verify >= 5s alive without crash.
param(
    [Parameter(Mandatory)] [string] $PackageZip,
    [Parameter(Mandatory)] [string] $WorkDirectory,
    [int] $MinAliveSeconds = 5
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$PackageZip = (Resolve-Path -LiteralPath $PackageZip).Path
$packageName = [IO.Path]::GetFileNameWithoutExtension($PackageZip)
if (Test-Path -LiteralPath $WorkDirectory) { Remove-Item -LiteralPath $WorkDirectory -Recurse -Force }
$WorkDirectory = (New-Item -ItemType Directory -Force -Path $WorkDirectory).FullName
Expand-Archive -LiteralPath $PackageZip -DestinationPath $WorkDirectory
$folder = Join-Path $WorkDirectory $packageName
$layoutValidator = Join-Path $PSScriptRoot '../build/package_layout.py'
& python $layoutValidator $folder --archive $PackageZip
if ($LASTEXITCODE -ne 0) { throw "Extracted package failed layout validation (exit $LASTEXITCODE)" }
$exe = Join-Path $folder 'SimpleWAMP.exe'

function Assert-LauncherVersionInfo([string] $Version, $Info) {
    $fixedFile = "$($Info.FileMajorPart).$($Info.FileMinorPart).$($Info.FileBuildPart).$($Info.FilePrivatePart)"
    $fixedProduct = "$($Info.ProductMajorPart).$($Info.ProductMinorPart).$($Info.ProductBuildPart).$($Info.ProductPrivatePart)"
    $numeric = ($Version -split '-', 2)[0] + '.0'
    if ($Info.FileVersion -cne $Version -or $Info.ProductVersion -cne $Version -or
        $fixedFile -cne $numeric -or $fixedProduct -cne $numeric) {
        throw "Expected EXE version strings $Version and fixed versions $numeric; got strings $($Info.FileVersion), $($Info.ProductVersion) and fixed $fixedFile, $fixedProduct."
    }
    $author = 'ID' + [char]0x017E + 'OR'
    $copyright = [string][char]0x00A9 + ' 2026 ' + $author
    if ($Info.CompanyName -cne $author -or $Info.LegalCopyright -cne $copyright) {
        throw 'Expected exact EXE CompanyName and LegalCopyright strings.'
    }
}

# The Python validator has already checked the metadata and the resource in the extracted EXE.
$version = (Get-Content -LiteralPath (Join-Path $folder 'app/docs/BUILD-INFO.txt') -TotalCount 2)[1].Substring('Version: '.Length)
Assert-LauncherVersionInfo $version ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe))

function Assert-DefaultLauncherIni([string] $Text) {
    $actual = $Text.Replace("`r`n", "`n")
    foreach ($language in 'cs', 'en') {
        $expected = @(
            '[servers]', 'apache_port=8080', 'mariadb_port=3307', 'php=8.4', 'php_errors=1', 'strict_sql=1', '',
            '[launcher]', 'root_directory={path}/root', "language=$language", 'auto_start=1',
            'open_browser=0', 'start_minimized=0', 'minimize_to_tray=0', 'close_to_tray=1', 'theme=system', ''
        ) -join "`n"
        if ($actual -ceq $expected) { return }
    }
    throw 'Unexpected first-start defaults in app/settings/simplewamp.ini'
}

function Get-CrashEvents([DateTime] $SinceUtc) {
    try {
        $filter = @{
            LogName = 'Application'
            ProviderName = @('Application Error', '.NET Runtime')
            StartTime = $SinceUtc.AddSeconds(-2)
        }
        return @(Get-WinEvent -FilterHashtable $filter -ErrorAction SilentlyContinue |
            Where-Object { $_.Message -match 'SimpleWAMP\.exe' })
    } catch {
        return @()
    }
}

function Write-CrashDiagnostics([Diagnostics.Process] $Proc, [string] $StdoutLog, [string] $StderrLog, [string] $CrashLog, [string] $LauncherLog, [DateTime] $SinceUtc) {
    Write-Host '=== Smoke start failure diagnostics ==='
    if ($Proc) {
        try { $Proc.Refresh() } catch { }
        if ($Proc.HasExited) {
            $hex = ('0x{0:X8}' -f ($Proc.ExitCode -band 0xFFFFFFFFL))
            Write-Host "Process PID=$($Proc.Id) exited=True exitCode=$($Proc.ExitCode) ($hex)"
        } else {
            Write-Host "Process PID=$($Proc.Id) exited=False mainWindowHandle=$($Proc.MainWindowHandle)"
        }
    }
    foreach ($entry in @(
        @{ Name = 'stderr'; Path = $StderrLog },
        @{ Name = 'stdout'; Path = $StdoutLog },
        @{ Name = 'app/logs/crash.log'; Path = $CrashLog },
        @{ Name = 'app/logs/simplewamp.log'; Path = $LauncherLog }
    )) {
        if ($entry.Path -and (Test-Path -LiteralPath $entry.Path -PathType Leaf)) {
            $content = [IO.File]::ReadAllText($entry.Path).Trim()
            if ($content) {
                Write-Host "--- $($entry.Name) ---"
                Write-Host $content
            }
        }
    }
    $events = @(Get-CrashEvents $SinceUtc)
    if ($events.Count -gt 0) {
        Write-Host '--- Windows Event Log (Application Error / .NET Runtime) ---'
        foreach ($ev in $events) {
            Write-Host "[$($ev.TimeCreated)] $($ev.ProviderName) (ID $($ev.Id)):"
            Write-Host $ev.Message
        }
    }
}

# Let the real launcher create defaults. This smoke check needs a rendered window,
# not live servers; integration scenarios use free ports and check server readiness.
$settingsPath = Join-Path $folder 'app/settings/simplewamp.ini'
if (Test-Path -LiteralPath $settingsPath) {
    throw 'Fresh package must not contain app/settings/simplewamp.ini'
}

$stdoutLog = Join-Path $WorkDirectory 'smoke-stdout.log'
$stderrLog = Join-Path $WorkDirectory 'smoke-stderr.log'
$launcherLog = Join-Path $folder 'app/logs/simplewamp.log'
$crashLog = Join-Path $folder 'app/logs/crash.log'
$exitId = [Guid]::NewGuid().ToString('N')
$signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
$proc = $null
$startUtc = [DateTime]::UtcNow

try {
    $proc = Start-Process -FilePath $exe -WorkingDirectory $folder `
        -ArgumentList @('--ci-exit-event', $exitId) `
        -RedirectStandardOutput $stdoutLog -RedirectStandardError $stderrLog -PassThru

    $waitRender = [Diagnostics.Stopwatch]::StartNew()
    $sawRender = $false
    while ($waitRender.Elapsed.TotalSeconds -lt 30) {
        $proc.Refresh()
        if ($proc.HasExited) {
            $hex = ('0x{0:X8}' -f ($proc.ExitCode -band 0xFFFFFFFFL))
            throw "SimpleWAMP exited before First render (exit $($proc.ExitCode) / $hex)"
        }
        if ((Test-Path -LiteralPath $launcherLog -PathType Leaf) -and
            (Select-String -LiteralPath $launcherLog -SimpleMatch 'First render' -Quiet)) {
            $sawRender = $true
            break
        }
        Start-Sleep -Milliseconds 200
    }
    if (!$sawRender) {
        throw 'Timed out waiting for First render in app/logs/simplewamp.log'
    }
    Write-Host "Smoke start: First render logged in $([Math]::Round($waitRender.Elapsed.TotalSeconds, 2))s (PID $($proc.Id))"

    $aliveWatch = [Diagnostics.Stopwatch]::StartNew()
    while ($aliveWatch.Elapsed.TotalSeconds -lt $MinAliveSeconds) {
        $proc.Refresh()
        if ($proc.HasExited) {
            $hex = ('0x{0:X8}' -f ($proc.ExitCode -band 0xFFFFFFFFL))
            throw "SimpleWAMP crashed $([Math]::Round($aliveWatch.Elapsed.TotalSeconds, 2))s after First render (exit $($proc.ExitCode) / $hex)"
        }
        if ((Test-Path -LiteralPath $crashLog -PathType Leaf) -and ([IO.File]::ReadAllText($crashLog).Trim().Length -gt 0)) {
            throw 'SimpleWAMP recorded an unhandled exception in app/logs/crash.log'
        }
        Start-Sleep -Milliseconds 250
    }
    $proc.Refresh()
    if ($proc.MainWindowHandle -eq [IntPtr]::Zero) {
        throw 'SimpleWAMP has no visible MainWindowHandle after surviving 5s'
    }
    Write-Host "Smoke start: stayed alive $([Math]::Round($aliveWatch.Elapsed.TotalSeconds, 2))s with HWND $($proc.MainWindowHandle)"

    if (!$signal.Set() -or !$proc.WaitForExit(60000)) {
        throw 'SimpleWAMP did not exit after --ci-exit-event signal'
    }
    if ($proc.ExitCode -ne 0) {
        $hex = ('0x{0:X8}' -f ($proc.ExitCode -band 0xFFFFFFFFL))
        throw "SimpleWAMP exited with non-zero code $($proc.ExitCode) ($hex)"
    }
    if ((Test-Path -LiteralPath $crashLog -PathType Leaf) -and ([IO.File]::ReadAllText($crashLog).Trim().Length -gt 0)) {
        throw 'app/logs/crash.log is non-empty after smoke start'
    }
    if ((Test-Path -LiteralPath $stderrLog -PathType Leaf) -and ([IO.File]::ReadAllText($stderrLog).Trim().Length -gt 0)) {
        throw 'stderr is non-empty after smoke start'
    }
    $events = @(Get-CrashEvents $startUtc)
    if ($events.Count -gt 0) {
        throw "Detected $($events.Count) Application Error / .NET Runtime crash event(s) for SimpleWAMP.exe"
    }
    if (!(Test-Path -LiteralPath $settingsPath -PathType Leaf)) {
        throw 'First start did not create app/settings/simplewamp.ini'
    }
    Assert-DefaultLauncherIni ([IO.File]::ReadAllText($settingsPath, [Text.UTF8Encoding]::new($false, $true)))
    Write-Host 'PASS first start: app/settings/simplewamp.ini contains the default settings'
    Write-Host 'PASS smoke start: real window rendered, lived >= 5s, zero crash events/stderr, clean exit 0'
} catch {
    Write-CrashDiagnostics $proc $stdoutLog $stderrLog $crashLog $launcherLog $startUtc
    throw
} finally {
    if ($proc) {
        if (!$proc.HasExited) { $proc.Kill(); [void] $proc.WaitForExit(15000) }
        $proc.Dispose()
    }
    $signal.Dispose()
}
exit 0
