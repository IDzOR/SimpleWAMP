[CmdletBinding(DefaultParameterSetName = 'Package')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Package')] [string] $PackageZip,
    [Parameter(Mandatory, ParameterSetName = 'Package')] [string] $WorkDirectory,
    [Parameter(ParameterSetName = 'Package')] [string] $ComponentZips,
    [Parameter(ParameterSetName = 'Package')] [switch] $OnlyComponents,
    [Parameter(ParameterSetName = 'Package')] [string] $Readme = (Join-Path $PSScriptRoot '../docs/GUIDE.md'),
    [Parameter(Mandatory, ParameterSetName = 'Screenshots')] [string] $ScreenshotDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($PSCmdlet.ParameterSetName -eq 'Screenshots') {
    if (@(Get-ChildItem -LiteralPath $ScreenshotDirectory -Filter '*.png' -File).Count -ne 48) {
        throw 'Expected exactly 48 PNG screenshots'
    }
    foreach ($language in 'en','cs') {
        foreach ($theme in 'light','dark') {
            foreach ($dpi in 100,150,200) {
                foreach ($page in 'general','settings','php','about') {
                    $png = Join-Path $ScreenshotDirectory "$page-$theme-$dpi-$language.png"
                    if (!(Test-Path -LiteralPath $png -PathType Leaf)) { throw "Missing screenshot $png" }
                }
            }
        }
    }
    Write-Host 'PASS: 48 screenshots named <page>-<theme>-<dpi>-<language>.png (en/cs)'
    exit 0
}

$PackageZip = (Resolve-Path -LiteralPath $PackageZip).Path
$packageName = [IO.Path]::GetFileNameWithoutExtension($PackageZip)
$WorkDirectory = (New-Item -ItemType Directory -Force -Path $WorkDirectory).FullName
$launchers = [Collections.Generic.List[Diagnostics.Process]]::new()
$exitSignals = [Collections.Generic.List[Threading.EventWaitHandle]]::new()
$publicCopy = $null

function New-Copy([string] $Scenario, [string] $Parent = $WorkDirectory) {
    $destination = Join-Path $Parent $Scenario
    Expand-Archive -LiteralPath $PackageZip -DestinationPath $destination
    $folder = Join-Path $destination $packageName
    if (!(Test-Path -LiteralPath (Join-Path $folder 'SimpleWAMP.exe') -PathType Leaf)) {
        throw "Package did not contain $folder/SimpleWAMP.exe"
    }
    return $folder
}

function Get-StackProcesses([string] $Folder) {
    $paths = @('SimpleWAMP.exe', 'components/apache2/bin/httpd.exe', 'components/mysql/bin/mariadbd.exe', 'components/mysql/bin/mariadb.exe') |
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

function Start-Launcher([string] $Folder, [string] $ExitId, [string] $WorkingDirectory = $WorkDirectory) {
    $options = @{ FilePath = (Join-Path $Folder 'SimpleWAMP.exe'); WorkingDirectory = $WorkingDirectory; PassThru = $true }
    if ($ExitId) { $options.ArgumentList = @('--ci-exit-event', $ExitId) }
    $proc = Start-Process @options
    $launchers.Add($proc)
    return $proc
}

function Wait-StackReady([string] $Folder, [int] $WebPort, [int] $DbPort) {
    $log = Join-Path $Folder 'app/logs/simplewamp.log'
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
    if ($reply.StatusCode -ne 200 -or $reply.Content -notmatch 'PHP <strong>\d+\.\d+' -or
        $reply.Content -notmatch 'Apache <strong>2\.\d+\.\d+<' -or $reply.Content -notmatch 'MariaDB <strong>\d+\.\d+\.\d+<') {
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

function Read-IniShared([string] $Path) {
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
        ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try {
        $reader = [IO.StreamReader]::new($fs, [Text.Encoding]::UTF8, $true)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $fs.Dispose() }
}

function Set-Ports([string] $Folder, [int] $WebPort, [int] $DbPort, [switch] $StartMinimized, [switch] $NoAutoStart) {
    $ini = Join-Path $Folder 'app/settings/simplewamp.ini'
    $lines = @('[servers]', "apache_port=$WebPort", "mariadb_port=$DbPort", '[launcher]', 'language=en', 'close_to_tray=1')
    if ($StartMinimized) { $lines += 'start_minimized=1' }
    if ($NoAutoStart) { $lines += 'auto_start=0' }
    [IO.File]::WriteAllLines($ini, $lines, [Text.UTF8Encoding]::new($false))
}

function Invoke-DatabaseDiagnostic([string] $Folder, [int] $Port) {
    Write-Host 'diagnostic: packaged MariaDB accounts and TCP authentication'
    $PSNativeCommandUseErrorActionPreference = $false
    $client = Join-Path $Folder 'components/mysql/bin/mariadb.exe'
    $dbArgs = @('--no-defaults', '--protocol=TCP', '--host=127.0.0.1', "--port=$Port", '--user=root',
        '--connect-timeout=5', '--batch')
    # Inspect only plugin names under auth_or, never JSON containing password hashes.
    $sql = "SELECT QUOTE(User),QUOTE(Host),JSON_UNQUOTE(JSON_EXTRACT(Priv,'$.plugin')),IFNULL(JSON_EXTRACT(Priv,'$.auth_or[*].plugin'),'none') AS alternative_plugins FROM mysql.global_priv; SHOW DATABASES;"
    $inventory = & $client @dbArgs '--password=simplew' "--execute=$sql" 2>&1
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

function Run-SelfTest([string] $Folder, [string] $Run, $RootPassword = $null) {
    $out = Join-Path $Folder "app/logs/selftest-$Run-stdout.log"
    $err = Join-Path $Folder "app/logs/selftest-$Run-stderr.log"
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

function Invoke-SelfTest([string] $Folder, [string] $Run, $RootPassword = $null, [int] $ExpectedExit = 0) {
    $result = Run-SelfTest $Folder $Run $RootPassword
    if ($result.Code -ne $ExpectedExit) { throw "Self-test $Run returned $($result.Code); expected $ExpectedExit" }
    if ($ExpectedExit -eq 0 -and !$result.Out.Contains('Self-test passed')) {
        throw "Self-test $Run did not write success to its redirected console"
    }
}

function Write-PathCompatibilityResult([string] $Outcome) {
    $resultPath = Join-Path $WorkDirectory 'path-compatibility.txt'
    $document = Join-Path $WorkDirectory 'GUIDE.md'
    $marker = '<!-- PATH_COMPATIBILITY_RESULT -->'
    $source = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $Readme).Path)
    if (!$source.Contains($marker)) { throw 'GUIDE.md lacks the path compatibility result placeholder' }
    $summary = "Path compatibility (Windows): $Outcome"
    [IO.File]::WriteAllText($resultPath, "$summary`n")
    [IO.File]::WriteAllText($document, ($source -replace ('(?m)^' + [regex]::Escape($marker) + '.*$'), $summary))
    Write-Host $summary
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $summary }
}

function Get-PhpStartupWarnings([string] $Folder) {
    $log = Join-Path $Folder 'app/logs/php_error.log'
    if (Test-Path -LiteralPath $log) {
        Select-String -LiteralPath $log -SimpleMatch 'PHP Startup:' | ForEach-Object { $_.Line }
    }
}

function Assert-PhpMyAdminLogin([string] $Folder, [int] $Port) {
    $secret = [IO.File]::ReadAllText((Join-Path $Folder 'app/settings/phpmyadmin.secret'))
    if ($secret -cnotmatch '\A[0-9a-f]{32}\z') { throw 'The launcher did not create the phpMyAdmin cookie key' }
    $base = "http://127.0.0.1:$Port/phpmyadmin/"
    # Series 4.9 asks the server for messages in the page language, so an English login would hide a missing one.
    # PowerShell names en-US in its User-Agent and phpMyAdmin prefers that to its default language.
    $session = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
    $session.Headers['Accept-Language'] = 'cs'
    $page = Invoke-WebRequest -Uri "${base}index.php" -WebSession $session -NoProxy -TimeoutSec 60
    $form = @{}
    foreach ($field in [regex]::Matches($page.Content, '<input[^>]*type="hidden"[^>]*>')) {
        $name = [regex]::Match($field.Value, 'name="([^"]+)"').Groups[1].Value
        if ($name) { $form[$name] = [Net.WebUtility]::HtmlDecode([regex]::Match($field.Value, 'value="([^"]*)"').Groups[1].Value) }
    }
    if (!$form.token) { throw 'phpMyAdmin did not show its login form' }
    $form.pma_username = 'root'
    $form.pma_password = 'simplew'
    $form.server = '1'
    # Series 4.9 has separate pages, 5.x uses routes.
    $old = $page.Content -notmatch 'route='
    if (!$old) { $form.route = '/' }
    $page = Invoke-WebRequest -Uri "${base}index.php$(if (!$old) { '?route=/' })" -Method Post -Body $form -WebSession $session -NoProxy -TimeoutSec 60
    if ($page.Content -match 'blowfish_secret') { throw 'phpMyAdmin rejected its cookie key' }
    if ($page.Content -match '/check-relations|chk_rel\.php') { throw 'phpMyAdmin has no configuration storage in the packaged database' }
    # The first page can look logged in although the login cookies were never set.
    $page = Invoke-WebRequest -Uri "$base$(if ($old) { 'server_databases.php' } else { 'index.php?route=/server/databases' })" -WebSession $session -NoProxy -TimeoutSec 60
    if ($page.Content -match 'name="pma_username"' -or $page.Content -notmatch 'logout') { throw 'phpMyAdmin did not stay logged in as root' }
    if ($page.Content -notmatch '<html lang=["'']cs["'']') { throw 'phpMyAdmin was not tested in Czech' }
}

function Invoke-ComponentScenarios {
    # Replace components in an open launcher with stopped servers, then start them with the Overview buttons.
    # Every PHP is tested together with all other component ZIPs in the folder.
    $all = @(Get-ChildItem -LiteralPath $ComponentZips -Filter '*.zip' -File)
    # Old branches bring their own folder and are installed from the PHP page.
    $phpZips = @($all | Where-Object { $_.Name -match '^php-\d' -and (Get-ComponentFolder $_.FullName) -eq 'components/php' })
    $others = @($all | Where-Object Name -notmatch '^(php-\d|phpmyadmin-4)')
    if (!$phpZips) { throw "No PHP component in $ComponentZips" }
    foreach ($zip in $phpZips) {
        $branch = [regex]::Match($zip.Name, '^php-(\d+\.\d+)\.').Groups[1].Value
        $folder = New-Copy "components $($zip.BaseName)"
        [void](Invoke-PhpPathProbe $folder "PHP $branch swap" -ExpectedPhp $branch -NewComponents (@($zip) + $others).FullName)
        Assert-NoStackProcesses $folder
        Write-Host "PASS components: $($zip.BaseName) with $(if ($others) { $others.BaseName -join ', ' } else { 'the packaged components' })"
    }
}

function Invoke-PhpPageScenario {
    # Download, use and delete PHP versions on the PHP page while both servers run. A local server replaces GitHub.
    $served = (New-Item -ItemType Directory -Force -Path (Join-Path $WorkDirectory 'served')).FullName
    Copy-Item -Path (Join-Path $ComponentZips '*.zip') -Destination $served
    $folder = New-Copy 'PHP page'
    $ports = @(New-Ports 3)
    $index = [IO.File]::ReadAllText((Join-Path $ComponentZips 'components.json')) | ConvertFrom-Json
    foreach ($package in $index.packages) { $package.url = "http://127.0.0.1:$($ports[2])/$($package.id).zip" }
    [IO.File]::WriteAllText((Join-Path $served 'components.json'), ($index | ConvertTo-Json -Depth 5))
    $branches = @($index.packages | Where-Object { $_.component -eq 'php' -and $_.branch -ne '8.4' } | ForEach-Object branch)
    Set-Ports $folder $ports[0] $ports[1]
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ci-mysqli.php') -Destination (Join-Path $folder 'root/probe-mysqli.php')
    $log = Join-Path $folder 'app/logs/simplewamp.log'
    $exitId = [Guid]::NewGuid().ToString('N')
    $signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
    $exitSignals.Add($signal)
    $web = Start-Process python -ArgumentList '-m', 'http.server', $ports[2], '--bind', '127.0.0.1' -WorkingDirectory $served -PassThru `
        -RedirectStandardOutput (Join-Path $WorkDirectory 'served-out.log') -RedirectStandardError (Join-Path $WorkDirectory 'served-err.log')
    $launchers.Add($web)

    function Press([string] $Name) {
        Wait-Until "button '$Name'" { [SimpleWampCiWindow]::FindButton($proc.Id, $Name) -ne [IntPtr]::Zero } 30
        if (![SimpleWampCiWindow]::Click([SimpleWampCiWindow]::FindButton($proc.Id, $Name))) { throw "Could not click $Name" }
    }
    function Count-Log([string] $Pattern) { @(Select-String -LiteralPath $log -Pattern $Pattern).Count }
    function Get-Probe {
        # The servers restart meanwhile, so a failed request only means "not yet".
        try { (Invoke-WebRequest -Uri "http://127.0.0.1:$($ports[0])/probe-mysqli.php?port=$($ports[1])" -NoProxy -TimeoutSec 20).Content | ConvertFrom-Json } catch { }
    }
    function Use-Php([string] $Branch) {
        Press $Branch
        $ready = Count-Log 'Apache: ready on'
        Press 'Use'
        Wait-Until "Apache with PHP $Branch" { (Count-Log 'Apache: ready on') -gt $ready }
        $phpLog = Join-Path $folder 'app/logs/php_error.log'
        $before = if (Test-Path -LiteralPath $phpLog) { @(Get-Content -LiteralPath $phpLog).Count } else { 0 }
        $reply = (Invoke-WebRequest -Uri "http://127.0.0.1:$($ports[0])/probe-mysqli.php?port=$($ports[1])" -NoProxy -TimeoutSec 20).Content | ConvertFrom-Json
        if (!([string] $reply.version).StartsWith("$Branch.") -or $reply.db_version -notmatch 'MariaDB' -or $reply.error) {
            throw "PHP $Branch did not answer correctly: $($reply | ConvertTo-Json -Compress)"
        }
        Assert-HttpOk $ports[0]
        Assert-PhpMyAdminLogin $folder $ports[0]
        # phpMyAdmin 5.2.3 is older than PHP 8.6 and logs harmless deprecations of its own code there.
        $new = @(if (Test-Path -LiteralPath $phpLog) {
            Get-Content -LiteralPath $phpLog | Select-Object -Skip $before | Where-Object { $_ -notmatch 'PHP Deprecated: .*[\\/]phpmyadmin[\\/]vendor[\\/]' }
        })
        if ($new.Count) { $new | Select-Object -Last 30 | Write-Host; throw "PHP $Branch wrote to its error log" }
        Write-Host "PASS PHP page: $($reply.version), database, start page and phpMyAdmin"
    }

    $env:SIMPLEWAMP_TEST_COMPONENT_INDEX = "http://127.0.0.1:$($ports[2])/components.json"
    try {
        $proc = Start-Launcher $folder $exitId $WorkDirectory
        Wait-StackReady $folder $ports[0] $ports[1]
        Press 'PHP versions'
        # Each switch must reach its server; the second round turns both back on.
        foreach ($on in $false, $true) {
            Press 'Show PHP errors'
            Wait-Until "PHP errors shown: $on" { $reply = Get-Probe; $reply -and !$reply.error -and ($reply.display_errors -eq '1') -eq $on }
            Press 'MariaDB strict mode'
            Wait-Until "strict mode: $on" { $reply = Get-Probe; $reply -and !$reply.error -and [bool] $reply.sql_mode -eq $on }
        }
        Write-Host 'PASS PHP page: PHP errors and MariaDB strict mode'
        foreach ($branch in $branches) {
            Press $branch
            Press 'Download'
            Wait-Until "download of PHP $branch" { (Count-Log "Installed php-$([regex]::Escape($branch))\.\S+ into php-$([regex]::Escape($branch))$") -eq 1 } 120
            Use-Php $branch
        }
        $source = @(Get-ChildItem -Path (Join-Path $PSScriptRoot '../.cache/php-8.3.*-x64.zip'))[-1]
        # Browsers keep silent connections open; Apache alone would wait for them for up to a minute.
        $idle = @(1..3 | ForEach-Object { [Net.Sockets.TcpClient]::new('127.0.0.1', $ports[0]) })
        try {
            Start-Sleep -Seconds 1
            $forced = Count-Log 'Apache: closing connections that are still open'
            $watch = [Diagnostics.Stopwatch]::StartNew()
            Use-Php '8.4'
            if ((Count-Log 'Apache: closing connections that are still open') -ne $forced + 1) { throw 'The silent connections did not hold Apache, so this test proves nothing' }
            if ((Count-Log 'Settings apply failed') -or (Select-String -LiteralPath (Join-Path $folder 'app/logs/error.log') -SimpleMatch 'AH00098' -Quiet)) {
                throw 'Switching PHP with open connections was reported as a failure'
            }
            Write-Host "PASS PHP page: switched with open browser connections in $([int] $watch.Elapsed.TotalSeconds) s including the page checks"
        } finally { $idle | ForEach-Object { $_.Dispose() } }
        foreach ($branch in $branches) {
            Press $branch
            Press 'Delete'
            Press 'Delete'
            Wait-Until "deletion of PHP $branch" { !(Test-Path -LiteralPath (Join-Path $folder "components/php-$branch")) } 30
        }
        if (!$source) { throw 'The php.net archive of PHP 8.3 is not in the build cache' }
        else {
            # A plain archive from php.net in a folder with any name works without edits.
            $foreign = Join-Path $folder "components/php.net $([char]0x017E)"
            [IO.Compression.ZipFile]::ExtractToDirectory($source.FullName, $foreign)
            Press 'Overview'
            Press 'PHP versions'
            Use-Php '8.3'
            if (Test-Path -LiteralPath (Join-Path $foreign 'php.ini')) { throw 'The php.net folder was changed' }
            Write-Host 'PASS PHP page: unmodified php.net archive in a folder with an accent'
            # A PHP whose Apache module cannot be loaded must bring the previous version back.
            Use-Php '8.4'
            Copy-Item -LiteralPath (Join-Path $foreign 'php8ts.dll') -Destination (Join-Path $foreign 'php8apache2_4.dll') -Force
            Press '8.3'
            Press 'Use'
            Wait-Until 'the previous PHP after a failed start' { (Count-Log 'PHP 8\.3 could not be started') -eq 1 } 120
            $reply = Get-Probe
            if (!$reply -or !$reply.version.StartsWith('8.4.') -or $reply.error) { throw "The previous PHP is not serving: $($reply | ConvertTo-Json -Compress)" }
            Write-Host 'PASS PHP page: previous PHP restored after a failed start'
        }
        # A reported error must not block the launcher while nobody confirms it.
        Press 'Overview'
        foreach ($i in 1, 2) { Press 'Stop' }
        Wait-Until 'both servers to stop' { !(Get-Process httpd, mariadbd -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$folder*" }) }
        $exe = Join-Path $folder 'components/apache2/bin/httpd.exe'
        Move-Item -LiteralPath $exe -Destination "$exe.away"
        $errors = Count-Log ' Error: '
        foreach ($i in 1, 2) { if ((Count-Log ' Error: ') -eq $errors) { Press 'Start'; Start-Sleep -Seconds 2 } }
        Wait-Until 'the reported error' { (Count-Log ' Error: ') -eq $errors + 1 }
        Move-Item -LiteralPath "$exe.away" -Destination $exe
        for ($try = 1; !($reply = Get-Probe) -or !$reply.db_version; $try++) {
            if ($try -gt 12) { throw 'The servers did not start after the reported error' }
            if ([SimpleWampCiWindow]::FindButton($proc.Id, 'Start') -ne [IntPtr]::Zero) { Press 'Start' }
            Start-Sleep -Seconds 3
        }
        Write-Host 'PASS PHP page: the launcher keeps working after a reported error'
        if (@(Get-ChildItem -LiteralPath (Join-Path $folder 'app/tmp') -Directory | Where-Object Name -match '^(download|delete)-').Count) { throw 'Temporary folders were left behind' }
        if (!$signal.Set() -or !$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0) { throw 'The launcher did not exit gracefully' }
        Assert-NoStackProcesses $folder
    } catch {
        foreach ($name in 'app/logs/simplewamp.log', 'app/logs/apache-console.log', 'app/logs/error.log', 'app/logs/php_error.log') {
            $path = Join-Path $folder $name
            if (Test-Path -LiteralPath $path) { Write-Host "--- $name"; Get-Content -LiteralPath $path -Tail 60 | Write-Host }
        }
        throw
    } finally {
        $env:SIMPLEWAMP_TEST_COMPONENT_INDEX = $null
        if (!$web.HasExited) { $web.Kill() }
    }
}

function Get-ComponentFolder([string] $Zip) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try { $roots = @($archive.Entries.FullName | ForEach-Object { ($_ -split '/')[0..1] -join '/' } | Sort-Object -Unique) }
    finally { $archive.Dispose() }
    if ($roots.Count -ne 1 -or $roots[0] -notmatch '^components/[\w.-]+$') { throw "Unexpected folders in $Zip`: $roots" }
    return $roots[0]
}

function Install-Component([string] $Folder, [string] $Zip) {
    $target = Get-ComponentFolder $Zip
    # The package has PHP in components/php-X.Y, a published PHP ZIP in components/php.
    $old = if ($target -eq 'components/php') { @(Get-ChildItem -LiteralPath (Join-Path $Folder 'components') -Directory -Filter 'php-*').FullName }
        else { Join-Path $Folder $target }
    $old | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | ForEach-Object { Remove-Item -LiteralPath $_ -Recurse -Force }
    [IO.Compression.ZipFile]::ExtractToDirectory($Zip, $Folder)
}

function Invoke-PhpPathProbe([string] $Folder, [string] $Label, [switch] $Unicode, [switch] $ExplorerDirectory,
    [string] $ExpectedMechanism = '', [switch] $ExpectDegraded, [string] $ExpectedPhp = '', [string[]] $NewComponents = @()) {
    $ports = @(New-Ports 2)
    Set-Ports $Folder $ports[0] $ports[1] -NoAutoStart:($NewComponents.Count -gt 0)
    $phpFolder = if ($NewComponents) { 'components/php' } else { 'components/php-8.4' }
    $probe = Join-Path $Folder 'root/probe-mysqli.php'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ci-mysqli.php') -Destination $probe
    $exitId = [Guid]::NewGuid().ToString('N')
    # Distinguish the target even if a different live copy has its own probe at the same relative path.
    Add-Content -LiteralPath $probe -Encoding utf8NoBOM -Value "// CI copy: $exitId"
    $signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
    $exitSignals.Add($signal)
    $cwd = if ($ExplorerDirectory) { $Folder } else { $WorkDirectory }
    $proc = Start-Launcher $Folder $exitId $cwd
    $launcherLog = Join-Path $Folder 'app/logs/simplewamp.log'
    $reply = $null
    $noAlias = $false
    $phpAlias = $null
    $junction = $null
    $createdJunction = $false
    $warning = [IntPtr]::Zero
    $mechanism = 'original'
    try {
        if ($Unicode) {
            $decisionPattern = 'PHP: using ASCII (8\.3 package path|junction \((created|reused|adopted)\)): (.+)$|PHP: no ASCII 8\.3 or junction path available; keeping original paths'
            Wait-Until 'the PHP alias decision' {
                (Test-Path -LiteralPath $launcherLog) -and
                (Select-String -LiteralPath $launcherLog -Pattern $decisionPattern -Quiet)
            }
            $decision = (Select-String -LiteralPath $launcherLog -Pattern $decisionPattern | Select-Object -Last 1).Matches[0]
            Select-String -LiteralPath $launcherLog -SimpleMatch ' PHP: ' | ForEach-Object { Write-Host $_.Line }
            $noAlias = !$decision.Groups[1].Success
            if ($noAlias) { $mechanism = "original; alias nedostupn`u{FD}" }
            else {
                $phpAlias = $decision.Groups[3].Value
                $mechanism = $decision.Groups[1].Value
                if ($decision.Groups[2].Success) {
                    $junction = $phpAlias
                    $createdJunction = $decision.Groups[2].Value -in @('created', 'adopted')
                    if ((Get-Item -LiteralPath $junction -Force).LinkType -ne 'Junction') { throw "Not a junction: $junction" }
                    if ((Get-FileHash -LiteralPath (Join-Path $junction 'root/probe-mysqli.php')).Hash -cne (Get-FileHash -LiteralPath $probe).Hash) {
                        throw 'PHP junction did not resolve to the probed package'
                    }
                }
            }
        }
        if ($ExpectedMechanism -and $mechanism -notlike $ExpectedMechanism) {
            throw "Expected PHP path mechanism '$ExpectedMechanism', got '$mechanism'"
        }
        if ($NewComponents) {
            Wait-Until 'the Start buttons' { [SimpleWampCiWindow]::FindButton($proc.Id, 'Start') -ne [IntPtr]::Zero }
            foreach ($zip in $NewComponents) { Install-Component $Folder $zip }
            # The first server's button changes to Stop, so the second click starts the other one.
            foreach ($ready in 1, 2) {
                Wait-Until "Start button $ready" { [SimpleWampCiWindow]::FindButton($proc.Id, 'Start') -ne [IntPtr]::Zero }
                if (![SimpleWampCiWindow]::Click([SimpleWampCiWindow]::FindButton($proc.Id, 'Start'))) { throw 'Could not click Start' }
                Wait-Until "$ready started server(s)" {
                    @(Select-String -LiteralPath $launcherLog -Pattern '(Apache|MariaDB): ready on').Count -ge $ready
                }
            }
        }
        Wait-StackReady $Folder $ports[0] $ports[1]
        if ($noAlias) {
            # Do not dismiss anything until both servers are running and the start page works.
            Wait-Until 'the localized PHP path warning' { [SimpleWampCiWindow]::FindPhpPathWarning($proc.Id) -ne [IntPtr]::Zero } 15
            $warning = [SimpleWampCiWindow]::FindPhpPathWarning($proc.Id)
            if (!(Select-String -LiteralPath $launcherLog -SimpleMatch 'Warning: PHP extensions such as mysqli may not load from a path with accents:' -Quiet)) {
                throw 'The localized PHP path warning was not logged'
            }
            Write-Host "PASS $Label`: HTTP works before dismissing the PHP path warning"
        }
        # Observe several idle timer ticks before the first DB client connects.
        Start-Sleep -Seconds 4
        $dbLog = Join-Path $Folder 'data/mysql/mysql_error.log'
        $aborts = @(Select-String -LiteralPath $dbLog -Pattern 'Aborted connection.*unauthenticated')
        if ($aborts.Count -ne 0) {
            $aborts | ForEach-Object { Write-Host $_.Line }
            throw 'Idle status probes created unauthenticated MariaDB connections'
        }
        Write-Host "PASS $Label`: zero unauthenticated MariaDB abort warnings after idle polling"
        $response = Invoke-WebRequest -Uri "http://127.0.0.1:$($ports[0])/probe-mysqli.php?port=$($ports[1])" -NoProxy -TimeoutSec 10
        $reply = $response.Content | ConvertFrom-Json
        Write-Host ("PHP via Apache [{0}, cwd {1}]: {2}" -f $Label, $cwd, ($reply | ConvertTo-Json -Compress))
        $expectedDir = [regex]::Match((Read-IniShared (Join-Path $Folder "$phpFolder/php.ini")), '(?m)^extension_dir\s*=\s*"([^"]+)"').Groups[1].Value
        $effectiveRoot = if ($phpAlias) { $phpAlias } else { $Folder }
        $expectedAliasIni = (Join-Path $effectiveRoot "$phpFolder/php.ini").Replace('\', '/')
        $expectedRealIni = (Join-Path $Folder "$phpFolder/php.ini").Replace('\', '/')
        $expectedAliasExt = (Join-Path $effectiveRoot "$phpFolder/ext").Replace('\', '/')
        if ($response.StatusCode -ne 200 -or $reply.sapi -ne 'apache2handler' -or
            ([string] $reply.loaded_ini).Replace('\', '/') -notin @($expectedAliasIni, $expectedRealIni) -or
            $expectedDir -ne $expectedAliasExt -or ([string] $reply.extension_dir).Replace('\', '/') -ne $expectedDir -or
            (!$ExpectDegraded -and $reply.mysqli_default_port -ne [string] $ports[1])) {
            throw 'Apache PHP did not load the generated package configuration on the selected path'
        }
        if ($ExpectDegraded) {
            # Without mysqli, its ini settings are not registered (mysqli_default_port is false).
            if (!$noAlias -or $reply.mysqli_loaded -isnot [bool] -or $reply.mysqli_loaded) {
                throw 'Expected Apache PHP diagnostics to report mysqli_loaded:false without an ASCII alias'
            }
            $outcome = 'PASS (expected limitation: no alias, warning shown)'
        } else {
            $warnings = @(Get-PhpStartupWarnings $Folder)
            if ($noAlias -or $reply.mysqli_loaded -ne $true -or $reply.db_version -notmatch 'MariaDB' -or $reply.error -or $warnings.Count -ne 0) {
                throw 'HTTP PHP did not complete mysqli and SELECT VERSION() without PHP Startup warnings'
            }
            Write-Host "PASS $Label`: HTTP mysqli extension, TCP authentication and SELECT VERSION() ($mechanism)"
            if ($ExpectedPhp) {
                if (!([string] $reply.version).StartsWith("$ExpectedPhp.")) { throw "Expected PHP $ExpectedPhp, got $($reply.version)" }
                $phpLog = Join-Path $Folder 'app/logs/php_error.log'
                if ((Test-Path -LiteralPath $phpLog) -and (Get-Item -LiteralPath $phpLog).Length) {
                    Get-Content -LiteralPath $phpLog | Write-Host
                    throw "PHP $ExpectedPhp reported problems with the packaged php.ini"
                }
            }
            Assert-PhpMyAdminLogin $Folder $ports[0]
            Write-Host "PASS $Label`: phpMyAdmin login on PHP $($reply.version)"
            $outcome = "PASS ($mechanism)"
        }
        if ($noAlias) {
            # The non-modal notice must NOT block Exit when left open.
            if ($warning -eq [IntPtr]::Zero) { throw 'PHP path notice was not displayed' }
        }
        if (!$signal.Set() -or !$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0) {
            throw 'Path-probe launcher did not exit gracefully'
        }
        if ($noAlias) { Write-Host "PASS $Label`: graceful exit succeeded without dismissing the non-modal notice" }
        if ($junction) {
            if ((Test-Path -LiteralPath $junction) -eq $createdJunction) {
                throw "Unexpected junction state after exit: $junction (created by launcher: $createdJunction)"
            }
            if (!(Test-Path -LiteralPath $probe -PathType Leaf)) { throw 'The target package contents were removed during junction cleanup' }
            Write-Host "PASS $Label`: junction lifecycle (created=$createdJunction); original package intact"
        }
        return $outcome
    } catch {
        Write-Host "Path compatibility failure [$Label] - PHP diagnostics ($Folder): $_"
        if (!$reply) { Write-Host 'No valid apache2handler diagnostics response (loaded ini and extension_dir unavailable)' }
        $proc.Refresh()
        Write-Host "Launcher PID $($proc.Id), exited=$($proc.HasExited), inspected PHP warning HWND=$warning"
        foreach ($path in 'app/logs/crash.log','app/logs/simplewamp.log','app/logs/apache-console.log','app/logs/mariadb-console.log','app/logs/error.log','data/mysql/mysql_error.log') {
            $detail = Join-Path $Folder $path
            if (Test-Path -LiteralPath $detail) {
                Write-Host "--- $path (last 60 lines) ---"
                Get-Content -LiteralPath $detail -Tail 60 | Write-Host
            }
        }
        throw
    } finally {
        $warnings = @(Get-PhpStartupWarnings $Folder)
        if ($warnings.Count) { $warnings | Write-Host }
        else { Write-Host "No PHP Startup warnings found in app/logs/php_error.log [$Label]" }
        Remove-Item -LiteralPath $probe -Force
        # Clicking away a genuine server failure is not part of the oracle. If the launcher
        # is stuck in a dialog, the outer finally will clean it up without masking the failure.
        if (!$proc.HasExited) { [void] $signal.Set() }
    }
}

function Invoke-BlockedAliasProbe {
    $parent = Join-Path $WorkDirectory 'forced no alias'
    $folder = New-Copy "Slo`u{17E}ka `u{10C}e`u{161}tina" $parent
    $shortError = [SimpleWampCiWindow]::SetShortName((Split-Path -Parent $folder), '')
    if ([SimpleWampCiWindow]::HasAsciiShortPath($folder)) {
        throw "Fallback fixture still has an ASCII short path (Win32 $shortError)"
    }
    # Block only the two exact, per-copy names, never the settings of the runner or other packages.
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $sessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $key = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::Unicode.GetBytes($folder))).ToLowerInvariant()
    $blockers = [Collections.Generic.List[string]]::new()
    $newRoots = [Collections.Generic.List[string]]::new()
    try {
        foreach ($location in 'LocalApplicationData','CommonApplicationData') {
            $base = [Environment]::GetFolderPath($location)
            if (!$base -or $base -match '[^\x00-\x7f]') { continue }
            $root = Join-Path $base "SimpleWAMP-links-$sid-$sessionId"
            if (!(Test-Path -LiteralPath $root)) {
                $acl = [Security.AccessControl.DirectorySecurity]::new()
                $acl.SetOwner($sid)
                $acl.SetAccessRuleProtection($true, $false)
                $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl',
                    'ContainerInherit, ObjectInherit', 'None', 'Allow'))
                try {
                    [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($root), $acl)
                    $newRoots.Add($root)
                } catch [UnauthorizedAccessException] {
                    Write-Host "Fallback fixture: $root is not writable by the runner account"
                    continue
                }
            }
            if ((Get-Item -LiteralPath $root -Force).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
                throw "Unexpected reparse point at fallback fixture root $root"
            }
            $blocker = Join-Path $root $key
            [IO.File]::Open($blocker, [IO.FileMode]::CreateNew).Dispose()
            $blockers.Add($blocker)
        }
        $result = Invoke-PhpPathProbe $folder "`u{159}`u{ED}zen`u{FD} fallback" -Unicode -ExpectedMechanism "original; alias nedostupn`u{FD}" -ExpectDegraded
        Assert-NoStackProcesses $folder
        foreach ($blocker in $blockers) {
            if (!(Test-Path -LiteralPath $blocker -PathType Leaf)) { throw "Launcher modified a foreign alias entry $blocker" }
        }
        return $result
    } finally {
        foreach ($blocker in $blockers) { Remove-Item -LiteralPath $blocker }
        foreach ($root in $newRoots) { [IO.Directory]::Delete($root) } # Non-recursive; never remove a junction's target.
    }
}

function Invoke-EmptyStubRepairProbe {
    $parent = Join-Path $WorkDirectory 'junction self repair'
    $folder = New-Copy "Slo`u{17E}ka `u{10C}e`u{161}tina" $parent
    $shortError = [SimpleWampCiWindow]::SetShortName((Split-Path -Parent $folder), '')
    if ([SimpleWampCiWindow]::HasAsciiShortPath($folder)) {
        return "NEOV`u{11A}`u{158}ENO (runner neposkytl absenci 8.3, Win32 $shortError)"
    }
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $sessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $key = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::Unicode.GetBytes($folder))).ToLowerInvariant()
    $base = [Environment]::GetFolderPath('LocalApplicationData')
    if (!$base -or $base -match '[^\x00-\x7f]') { return "NEOV`u{11A}`u{158}ENO (LocalApplicationData nen`u{ED} ASCII)" }
    $root = Join-Path $base "SimpleWAMP-links-$sid-$sessionId"
    $stub = Join-Path $root $key
    $createdRoot = $false
    try {
        if (!(Test-Path -LiteralPath $root)) {
            $acl = [Security.AccessControl.DirectorySecurity]::new()
            $acl.SetOwner($sid)
            $acl.SetAccessRuleProtection($true, $false)
            $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl',
                'ContainerInherit, ObjectInherit', 'None', 'Allow'))
            [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($root), $acl)
            $createdRoot = $true
        }
        [void](New-Item -ItemType Directory -Path $stub)
        $result = Invoke-PhpPathProbe $folder "oprava pr`u{E1}zdn`u{E9}ho pah`u{FD}lu" -Unicode -ExpectedMechanism 'junction (created)'
        Assert-NoStackProcesses $folder
        if (Test-Path -LiteralPath $stub) { throw "Repaired junction was not removed on exit: $stub" }
        return $result
    } finally {
        if (Test-Path -LiteralPath $stub) { Remove-Item -LiteralPath $stub -Force }
        if ($createdRoot -and (Test-Path -LiteralPath $root)) { try { [IO.Directory]::Delete($root) } catch { } }
    }
}

function Invoke-ShortAliasProbe {
    $parent = Join-Path $publicCopy '8.3 probe'
    $dest = (New-Item -ItemType Directory -Force -Path (Join-Path $parent "Slo`u{17E}ka `u{10C}e`u{161}tina")).FullName
    $shortError = [SimpleWampCiWindow]::SetShortName($dest, 'SWCI83')
    if (![SimpleWampCiWindow]::HasAsciiShortPath($dest)) {
        return "NEOV`u{11A}`u{158}ENO (runner neposkytl ASCII 8.3, Win32 $shortError)"
    }
    $folder = New-Copy "Slo`u{17E}ka `u{10C}e`u{161}tina" $parent
    $result = Invoke-PhpPathProbe $folder '8.3' -Unicode -ExplorerDirectory -ExpectedMechanism '8.3 package path'
    Assert-NoStackProcesses $folder
    return $result
}

function Invoke-PathCompatibilityScenarios {
    $cases = @(
        @{ Scenario = 'path with spaces'; Label = 'mezery'; Parent = $WorkDirectory; Unicode = $false; Explorer = $false },
        @{ Scenario = "Slo`u{17E}ka `u{10C}e`u{161}tina"; Label = "Slo`u{17E}ka `u{10C}e`u{161}tina"; Parent = $WorkDirectory; Unicode = $true; Explorer = $false },
        @{ Scenario = 'SimpleWAMP path test'; Label = 'Public/Documents'; Parent = $publicCopy; Unicode = $false; Explorer = $true }
    )
    $results = [Collections.Generic.List[string]]::new()
    $failed = $false
    foreach ($case in $cases) {
        $folder = $null
        try {
            $folder = New-Copy $case.Scenario $case.Parent
            if ($case.Unicode) {
                $shortError = [SimpleWampCiWindow]::SetShortName((Split-Path -Parent $folder), '')
                Write-Host "Accent fixture: remove only its own 8.3 name (Win32 $shortError); ASCII short path available: $([SimpleWampCiWindow]::HasAsciiShortPath($folder))"
            }
            $result = Invoke-PhpPathProbe $folder $case.Label -Unicode:$case.Unicode -ExplorerDirectory:$case.Explorer
            Assert-NoStackProcesses $folder
            if ($case.Unicode) {
                # Check the diagnostic for an actual Apache startup failure.
                Add-Content -LiteralPath (Join-Path $folder 'app/settings/httpd.conf') -Value "`nSimpleWampCiInvalidDirective On"
                $negative = Run-SelfTest $folder 'unicode-diagnostic'
                if ($negative.Code -ne 1 -or $negative.Error -notmatch 'Apache failed in a path containing non-ASCII characters') {
                    throw 'Failed Apache start in a Unicode path did not provide the expected advice'
                }
                Write-Host 'PASS: confirmed the Unicode-path error message with an intentionally invalid Apache template'
            }
            $results.Add("$($case.Label): $result")
        } catch {
            Write-Host "Path compatibility $($case.Label): $_"
            $results.Add("$($case.Label): FAIL (viz logy)")
            $failed = $true
        } finally {
            if ($case.Explorer -and $folder) {
                $artifacts = (New-Item -ItemType Directory -Force -Path (Join-Path $WorkDirectory 'Public Documents logs')).FullName
                foreach ($log in 'app/logs/simplewamp.log','app/logs/php_error.log','app/logs/error.log','data/mysql/mysql_error.log') {
                    $source = Join-Path $folder $log
                    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $artifacts }
                }
            }
        }
    }
    foreach ($fixture in @(@{ Label = "kr`u{E1}tk`u{E1} cesta 8.3"; Run = { Invoke-ShortAliasProbe } },
        @{ Label = "oprava pah`u{FD}lu junctionu"; Run = { Invoke-EmptyStubRepairProbe } },
        @{ Label = "kontroln`u{ED} fallback bez alias`u{16F}"; Run = { Invoke-BlockedAliasProbe } })) {
        try { $results.Add("$($fixture.Label): $(& $fixture.Run)") }
        catch {
            Write-Host "Path compatibility $($fixture.Label): $_"
            $results.Add("$($fixture.Label): FAIL (viz logy)")
            $failed = $true
        }
    }
    Write-PathCompatibilityResult (($results -join '; ') + ". PASS u sc`u{E9}n`u{E1}`u{159}`u{16F} mezery, Slo`u{17E}ka `u{10C}e`u{161}tina (junction), Public/Documents a 8.3 potvrzuje skute`u{10D}n`u{E9} HTTP mysqli, p`u{159}ihl`u{E1}`u{161}en`u{ED} do MariaDB a SELECT VERSION(); PASS u fallbacku potvrzuje varov`u{E1}n`u{ED} p`u{159}i funk`u{10D}n`u{ED}m HTTP bez mysqli.")
    if ($failed) { throw 'At least one path compatibility probe failed' }
}

function Assert-NoStackProcesses([string] $Folder) {
    Wait-Until "the launcher and every server process in $Folder to exit" { @(Get-StackProcesses $Folder).Count -eq 0 } 15
}

try {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

public static class SimpleWampCiWindow
{
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", EntryPoint = "SetFileShortNameW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool SetFileShortName(SafeFileHandle file, string name);
    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetShortPathName(string path, StringBuilder shortPath, uint size);

    public static int SetShortName(string path, string name)
    {
        using (var file = CreateFile(path, 0x00010000, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero)) // DELETE, BACKUP_SEMANTICS
            return !file.IsInvalid && SetFileShortName(file, name) ? 0 : Marshal.GetLastWin32Error();
    }

    public static bool HasAsciiShortPath(string path)
    {
        var name = new StringBuilder(32768);
        uint size = GetShortPathName(path, name, (uint)name.Capacity);
        if (size == 0 || size >= name.Capacity) return false;
        foreach (char c in name.ToString()) if (c > 127) return false;
        return true;
    }
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hwnd);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, StringBuilder text,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    public static IntPtr FindPhpPathWarning(uint launcherId)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner != launcherId || !IsWindowVisible(window)) return true;
            EnumChildWindows(window, (child, unused) =>
            {
                if (!IsWindowVisible(child)) return true;
                var text = new StringBuilder(4096);
                IntPtr ignored;
                SendMessageTimeout(child, 0x000D, (IntPtr)text.Capacity, text, 2, 500, out ignored); // WM_GETTEXT
                var message = text.ToString();
                if (!message.Contains("PHP extensions such as mysqli") || !message.Contains("spaces are fine")) return true;
                found = child;
                return false;
            }, IntPtr.Zero);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindButton(uint launcherId, string name)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner != launcherId || !IsWindowVisible(window)) return true;
            EnumChildWindows(window, (child, unused) =>
            {
                if (!IsWindowVisible(child) || !IsWindowEnabled(child)) return true;
                var kind = new StringBuilder(256);
                GetClassName(child, kind, kind.Capacity);
                if (!kind.ToString().StartsWith("WindowsForms10.BUTTON.", StringComparison.OrdinalIgnoreCase)) return true;
                var text = new StringBuilder(256);
                IntPtr ignored;
                SendMessageTimeout(child, 0x000D, (IntPtr)text.Capacity, text, 2, 500, out ignored); // WM_GETTEXT
                if (text.ToString() != name) return true;
                found = child;
                return false;
            }, IntPtr.Zero);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    public static bool Click(IntPtr button)
    {
        IntPtr ignored;
        return SendMessageTimeout(button, 0x00F5, IntPtr.Zero, null, 2, 5000, out ignored) != IntPtr.Zero; // BM_CLICK
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hwnd);

    public static bool ClosePhpPathWarning(IntPtr dialog) => PostMessage(dialog, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
}
'@
    if ($OnlyComponents) {
        Invoke-ComponentScenarios
        Invoke-PhpPageScenario
        $global:LASTEXITCODE = 0
        return
    }

    # First headless run: use free ports on the runner and a fresh ZIP copy with a space in its path.
    $self = New-Copy 'self test'
    $currentIni = Join-Path $self 'app/settings/simplewamp.ini'
    if (Test-Path -LiteralPath $currentIni) {
        throw 'Fresh package must not contain simplewamp.ini'
    }
    $ports = @(New-Ports 2)
    Set-Ports $self $ports[0] $ports[1]
    $configured = Read-IniShared $currentIni
    Invoke-SelfTest $self 'first'
    if ((Read-IniShared $currentIni) -cne $configured) {
        throw 'First self-test unexpectedly rewrote simplewamp.ini'
    }
    $selfLog = Join-Path $self 'app/logs/simplewamp.log'
    if (!(Select-String -LiteralPath $selfLog -SimpleMatch "Apache: ready on 127.0.0.1:$($ports[0])" -Quiet) -or
        !(Select-String -LiteralPath $selfLog -SimpleMatch "MariaDB: ready on 127.0.0.1:$($ports[1])" -Quiet)) {
        throw 'First self-test did not run on the configured ports'
    }
    $dbLog = Join-Path $self 'data/mysql/mysql_error.log'
    $firstLog = [IO.File]::ReadAllText($dbLog)
    if (!$firstLog.Contains('Shutdown complete')) { throw 'First run did not record a clean MariaDB shutdown' }
    if ($firstLog -match 'Starting crash recovery') { throw 'Packaged datadir required crash recovery on first start' }
    Write-Host 'PASS: packaged self-test'

    # Reuse the same datadir and only inspect log text added by the second run.
    Invoke-SelfTest $self 'second'
    $secondLog = [IO.File]::ReadAllText($dbLog)
    if (!$secondLog.StartsWith($firstLog, [StringComparison]::Ordinal)) { throw 'MariaDB log was not preserved' }
    $newLog = $secondLog.Substring($firstLog.Length)
    if (!$newLog.Contains('Shutdown complete') -or $newLog -match 'Starting crash recovery') {
        throw 'Second MariaDB run did not shut down cleanly or performed crash recovery'
    }
    Write-Host 'PASS: second MariaDB startup did not perform crash recovery'

    # Keep path-specific failures from suppressing Job Object, single-instance, and password checks.
    $publicCopy = Join-Path (Join-Path $env:PUBLIC 'Documents') ("SimpleWAMP CI " + [Guid]::NewGuid().ToString('N'))
    $pathCompatibilityFailure = $null
    try { Invoke-PathCompatibilityScenarios } catch { $pathCompatibilityFailure = $_; Write-Host "Path compatibility check failed: $_" }

    if ($ComponentZips) { Invoke-ComponentScenarios; Invoke-PhpPageScenario }

    # Kill only the launcher and observe both Apache processes and MariaDB exit.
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
    Write-Host 'PASS: force-killing the launcher emptied both server jobs'

    # Both invalid credentials must fail at the DB step, not at startup or HTTP.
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
        Write-Host "PASS: $($case.Run) failed at MariaDB login and left no stack processes"
    }

    # One instance per folder, plus two independent live stacks at the same time.
    $first = New-Copy 'concurrent stack A'
    $other = New-Copy 'concurrent stack B'
    $ports = @(New-Ports 4)
    Set-Ports $first $ports[0] $ports[1] -StartMinimized
    Set-Ports $other $ports[2] $ports[3]
    $exitIdA = [Guid]::NewGuid().ToString('N')
    $exitA = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitIdA")
    $exitSignals.Add($exitA)
    $a = Start-Launcher $first $exitIdA
    $activationLog = Join-Path $first 'app/logs/simplewamp.log'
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
        Write-Host "Single-instance diagnostics for stack A (PID $($a.Id)):"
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
    $aLog = [IO.File]::ReadAllText((Join-Path $first 'data/mysql/mysql_error.log'))
    if (!$aLog.Contains('Shutdown complete')) { throw 'The Exit command did not gracefully stop MariaDB in stack A' }
    $now = @(Get-StackProcesses $other | Sort-Object ProcessId | ForEach-Object { $_.ProcessId })
    if ($b.HasExited -or ($stackB -join ',') -ne ($now -join ',')) { throw 'Stopping stack A affected stack B processes' }
    Assert-HttpOk $ports[2]
    if (!$exitB.Set() -or !$b.WaitForExit(60000) -or $b.ExitCode -ne 0) { throw 'Stack B did not close normally' }
    Assert-NoStackProcesses $other
    Write-Host 'PASS: duplicate activates the first; separate folders run independently'
    if ($pathCompatibilityFailure) { throw $pathCompatibilityFailure }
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
    if ($publicCopy -and (Test-Path -LiteralPath $publicCopy)) { Remove-Item -LiteralPath $publicCopy -Recurse -Force }
}

exit 0
