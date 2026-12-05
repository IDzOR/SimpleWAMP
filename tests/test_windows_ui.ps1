# Run with Windows PowerShell 5.1 for desktop System.Drawing and the native HWND capture.
param(
    [Parameter(Mandatory)] [string] $PackageZip,
    [Parameter(Mandatory)] [string] $WorkDirectory,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class RealLauncherWindow
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, string preference,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hwnd, EnumProc callback, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, StringBuilder text,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    public static IntPtr FindVisibleButton(IntPtr window, string name, bool enabled)
    {
        uint owner;
        if (GetWindowThreadProcessId(window, out owner) == 0) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(window, (child, _) =>
        {
            uint pid;
            if (GetWindowThreadProcessId(child, out pid) == 0 || pid != owner ||
                !IsWindowVisible(child) || (enabled && !IsWindowEnabled(child))) return true;
            var className = new StringBuilder(128);
            GetClassName(child, className, className.Capacity);
            if (!className.ToString().StartsWith("WindowsForms10.BUTTON.", StringComparison.OrdinalIgnoreCase)) return true;
            var caption = new StringBuilder(256);
            IntPtr ignored;
            if (SendMessageTimeout(child, 0x000D, (IntPtr)caption.Capacity, caption, 2, 1000, out ignored) != IntPtr.Zero &&
                caption.ToString() == name) // WM_GETTEXT
            {
                found = child;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static bool ClickButton(IntPtr button)
    {
        // WinForms ButtonBase handles BM_CLICK for flat/owner-drawn controls too.
        IntPtr ignored;
        return SendMessageTimeout(button, 0x00F5, IntPtr.Zero, IntPtr.Zero, 2, 5000, out ignored) != IntPtr.Zero;
    }
}
'@

$PackageZip = (Resolve-Path -LiteralPath $PackageZip).Path
$WorkDirectory = (New-Item -ItemType Directory -Force -Path $WorkDirectory).FullName
$OutputDirectory = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$registryPath = 'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
$preferenceName = 'AppsUseLightTheme'

function Wait-Until([string] $Description, [scriptblock] $Condition, [int] $Seconds = 30) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 200
    } while ($watch.Elapsed.TotalSeconds -lt $Seconds)
    throw "Timed out waiting for $Description"
}

function Get-FreePorts {
    $one = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $two = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try {
        $one.Start(); $two.Start()
        $one.LocalEndpoint.Port; $two.LocalEndpoint.Port
    } finally { $one.Stop(); $two.Stop() }
}

function Invoke-Button([IntPtr] $Hwnd, [string] $Name) {
    Wait-Until "visible enabled '$Name' button" { [RealLauncherWindow]::FindVisibleButton($Hwnd, $Name, $true) -ne [IntPtr]::Zero }
    $button = [RealLauncherWindow]::FindVisibleButton($Hwnd, $Name, $true)
    if ($button -eq [IntPtr]::Zero -or ![RealLauncherWindow]::ClickButton($button)) {
        throw "Could not send BM_CLICK to '$Name' (HWND $button)"
    }
    Write-Host "Sent BM_CLICK to '$Name' (HWND $button)"
}

function Test-TitleTheme([IntPtr] $Hwnd, [bool] $Dark) {
    [int] $actual = -1
    return ([RealLauncherWindow]::DwmGetWindowAttribute($Hwnd, 20, [ref] $actual, 4) -eq 0) -and
        ($actual -eq [int] $Dark)
}

function Save-WindowPng([IntPtr] $Hwnd, [string] $FileName) {
    $rect = New-Object RealLauncherWindow+Rect
    $dpi = [RealLauncherWindow]::GetDpiForWindow($Hwnd)
    if ($dpi -ne 96 -or ![RealLauncherWindow]::IsWindowVisible($Hwnd) -or [RealLauncherWindow]::IsIconic($Hwnd) -or
        ![RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $rect)) {
        throw "Expected a visible, non-minimized real window at 96 DPI, got $dpi DPI"
    }
    $bitmap = [Drawing.Bitmap]::new($rect.Right - $rect.Left, $rect.Bottom - $rect.Top)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $hdc = $graphics.GetHdc()
        try {
            if (![RealLauncherWindow]::PrintWindow($Hwnd, $hdc, 2)) { throw 'PrintWindow(PW_RENDERFULLCONTENT) failed' }
        } finally { $graphics.ReleaseHdc($hdc); $graphics.Dispose() }
        # Reject a wholly blank/unpainted capture, without asserting the layout this evidence is meant to expose.
        $colors = [Collections.Generic.HashSet[int]]::new()
        for ($x = 40; $x -lt $bitmap.Width - 40; $x += 7) {
            for ($y = 50; $y -lt $bitmap.Height - 40; $y += 7) {
                [void] $colors.Add($bitmap.GetPixel($x, $y).ToArgb())
            }
        }
        if ($colors.Count -lt 3) { throw 'PrintWindow returned a blank launcher client area' }
        $bitmap.Save($FileName, [Drawing.Imaging.ImageFormat]::Png)
        Write-Host "Captured $FileName ($dpi DPI, $($bitmap.Width)x$($bitmap.Height), actual launcher HWND $Hwnd)"
    } finally { $bitmap.Dispose() }
}

function Get-ServerStartLines([string] $LauncherLog) {
    return @(Select-String -LiteralPath $LauncherLog -Pattern ' (Apache|MariaDB): (started PID|signaled ap\d+_restart)' |
        ForEach-Object { $_.Line })
}

$existing = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($registryPath)
$hadPersonalizeKey = $null -ne $existing
if ($existing) { $existing.Dispose() }
$registry = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($registryPath)
$hadPreference = $preferenceName -in $registry.GetValueNames()
$oldValue = $null
if ($hadPreference) {
    $oldKind = $registry.GetValueKind($preferenceName)
    $oldValue = $registry.GetValue($preferenceName, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
}
$themeFailures = [Collections.Generic.List[string]]::new()
try {
    foreach ($theme in 'light','dark') {
        $isDark = $theme -eq 'dark'
        $registry.SetValue($preferenceName, [int] (!$isDark), [Microsoft.Win32.RegistryValueKind]::DWord)
        $dest = Join-Path $WorkDirectory "real window $theme"
        Expand-Archive -LiteralPath $PackageZip -DestinationPath $dest
        $folder = Join-Path $dest ([IO.Path]::GetFileNameWithoutExtension($PackageZip))
        $ports = @(Get-FreePorts)
        $ini = Join-Path $folder 'settings/simplewamp.ini'
        if (Test-Path -LiteralPath $ini) { throw 'Expected a fresh package with no simplewamp.ini' }
        # Import free ports on the real first start without seeding a SimpleWAMP INI.
        [IO.File]::WriteAllText((Join-Path $folder 'settings/usbwebserver.ini'),
            "[apache]`nport=$($ports[0])`n[mysql]`nport=$($ports[1])`n[algemeen]`nlang=English`n")
        $exitId = [Guid]::NewGuid().ToString('N')
        $signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
        $proc = $null
        $log = Join-Path $folder 'logs/simplewamp.log'
        try {
            $proc = Start-Process -FilePath (Join-Path $folder 'SimpleWAMP.exe') -WorkingDirectory $folder `
                -ArgumentList @('--ci-exit-event', $exitId) -PassThru
            Wait-Until 'the real launcher and both servers to start' {
                $proc.Refresh()
                $proc.MainWindowHandle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $log) -and
                    (Select-String -LiteralPath $log -SimpleMatch 'Apache: ready on' -Quiet) -and
                    (Select-String -LiteralPath $log -SimpleMatch 'MariaDB: ready on' -Quiet)
            } 60
            $hwnd = $proc.MainWindowHandle
            if (!(Test-TitleTheme $hwnd $isDark)) { throw "System theme at first start is not $theme" }
            Save-WindowPng $hwnd (Join-Path $OutputDirectory "$theme-first-start.png")
            $before = @(Get-ServerStartLines $log)
            if ($before.Count -ne 2) { throw 'Expected exactly two original server starts' }
            Invoke-Button $hwnd 'Settings'
            Invoke-Button $hwnd 'Close to the tray'
            Invoke-Button $hwnd 'Save'
            Wait-Until 'Save to persist the changed close-to-tray option' {
                Select-String -LiteralPath $ini -Pattern '^close_to_tray=0$' -Quiet
            }
            Wait-Until 'the Save operation to complete' { [RealLauncherWindow]::FindVisibleButton($hwnd, 'Save', $true) -ne [IntPtr]::Zero }
            $after = @(Get-ServerStartLines $log)
            if (($before -join "`n") -cne ($after -join "`n")) { throw 'A UI-only Save restarted or reloaded a server' }
            Invoke-Button $hwnd 'General'
            Wait-Until 'the General page to be visible' { [RealLauncherWindow]::FindVisibleButton($hwnd, 'Open localhost', $false) -ne [IntPtr]::Zero }
            Save-WindowPng $hwnd (Join-Path $OutputDirectory "$theme-after-save.png")
            if (!$isDark) {
                $registry.SetValue($preferenceName, 0, [Microsoft.Win32.RegistryValueKind]::DWord)
                $settingResult = [IntPtr]::Zero
                [void] [RealLauncherWindow]::SendMessageTimeout([IntPtr] 0xffff, 0x001A, [IntPtr]::Zero,
                    'ImmersiveColorSet', 2, 1000, [ref] $settingResult)
                Wait-Until 'a running System-theme launcher to apply dark mode' {
                    (Test-TitleTheme $hwnd $true) -and (Select-String -LiteralPath $log -SimpleMatch 'Theme applied: dark' -Quiet)
                }
                Write-Host 'PASS: active System theme followed AppsUseLightTheme and ImmersiveColorSet'
            }
            if (!$signal.Set() -or !$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0) {
                throw 'Real-window launcher did not exit gracefully'
            }
        } catch {
            if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log | Write-Host }
            $themeFailures.Add("${theme}: $_")
            Write-Host "Real-window failure [$theme]: $_"
        } finally {
            if ($proc) {
                if (!$proc.HasExited) { $proc.Kill(); [void] $proc.WaitForExit(15000) }
                $proc.Dispose()
            }
            $signal.Dispose()
        }
    }
    if ($themeFailures.Count) { throw ('Real-window checks failed: ' + ($themeFailures -join '; ')) }
    if (@(Get-ChildItem -LiteralPath $OutputDirectory -Filter '*.png' -File).Count -ne 4) { throw 'Expected four real-window PNGs' }
} finally {
    if ($hadPreference) { $registry.SetValue($preferenceName, $oldValue, $oldKind) }
    else { $registry.DeleteValue($preferenceName, $false) }
    $empty = $registry.SubKeyCount -eq 0 -and $registry.ValueCount -eq 0
    $registry.Dispose()
    if (!$hadPersonalizeKey -and $empty) { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($registryPath, $false) }
}
exit 0
