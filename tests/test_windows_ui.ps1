# Run with Windows PowerShell 5.1 for desktop System.Drawing and the native HWND capture.
param(
    [Parameter(Mandatory)] [string] $PackageZip,
    [Parameter(Mandatory)] [string] $WorkDirectory,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies 'System.Drawing' -TypeDefinition @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

public static class RealLauncherWindow
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public UIntPtr Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public MouseInput Mouse; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] input, int size);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    private static void SendMouse(uint flags, int x = 0, int y = 0)
    {
        var input = new Input { Mouse = new MouseInput { X = x, Y = y, Flags = flags } };
        if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input))) != 1)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "SendInput failed");
    }

    private static void MovePointer(int x, int y)
    {
        int width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        int relX = x - GetSystemMetrics(76), relY = y - GetSystemMetrics(77);
        SendMouse(0xC001, (relX * 65536 + 32768) / width, (relY * 65536 + 32768) / height);
    }

    public static void LeftDrag(int x, int y, int dx, int dy)
    {
        MovePointer(x, y);
        System.Threading.Thread.Sleep(60);
        SendMouse(0x0002);
        try
        {
            System.Threading.Thread.Sleep(150); // Let the UI enter the native modal move loop first.
            if (dx != 0 || dy != 0)
            {
                MovePointer(x + dx, y + dy);
                System.Threading.Thread.Sleep(120);
            }
        }
        finally { SendMouse(0x0004); }
    }

    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    public static IntPtr OpenComboList(IntPtr combo, bool open)
    {
        IntPtr popupHwnd;
        if (combo == IntPtr.Zero || SendMessageTimeout(combo, 0x014F, open ? (IntPtr)1 : IntPtr.Zero,
            IntPtr.Zero, 2, 1000, out popupHwnd) == IntPtr.Zero) return IntPtr.Zero;
        return popupHwnd;
    }
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, string text,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr hwnd);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hwnd, EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint threadId, EnumProc callback, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, StringBuilder text,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    public static IntPtr FindVisibleChildByBounds(IntPtr window, int left, int top, int right, int bottom)
    {
        uint owner;
        if (GetWindowThreadProcessId(window, out owner) == 0) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        bool duplicate = false;
        EnumChildWindows(window, (child, _) =>
        {
            uint pid;
            Rect bounds;
            if (GetWindowThreadProcessId(child, out pid) != 0 && pid == owner && IsWindowVisible(child) &&
                GetWindowRect(child, out bounds) && bounds.Left == left && bounds.Top == top &&
                bounds.Right == right && bounds.Bottom == bottom)
            {
                if (found != IntPtr.Zero) { duplicate = true; return false; }
                found = child;
            }
            return true;
        }, IntPtr.Zero);
        return duplicate ? IntPtr.Zero : found;
    }

    public static bool SendSystemCommand(IntPtr hwnd, int command)
    {
        IntPtr ignored;
        return SendMessageTimeout(hwnd, 0x0112, (IntPtr)command, IntPtr.Zero, 2, 3000, out ignored) != IntPtr.Zero;
    }

    public static bool RestoreViaNotifyIcon(IntPtr mainWindow)
    {
        uint processId;
        uint thread = GetWindowThreadProcessId(mainWindow, out processId);
        if (thread == 0) return false;
        // WinForms NotifyIcon has an unnamed hidden top-level HWND on this UI thread.
        // Deliver the shell's double-click callback without needing to open Explorer's overflow UI.
        EnumThreadWindows(thread, (candidate, _) =>
        {
            if (candidate == mainWindow || IsWindowVisible(candidate) ||
                !GetClassNameSafe(candidate).StartsWith("WindowsForms10.Window.", StringComparison.OrdinalIgnoreCase) ||
                GetWindowTextSafe(candidate).Length != 0) return true;
            IntPtr ignored;
            SendMessageTimeout(candidate, 0x0800, (IntPtr)1, (IntPtr)0x0203, 2, 1000, out ignored);
            return !IsWindowVisible(mainWindow);
        }, IntPtr.Zero);
        return IsWindowVisible(mainWindow) && !IsIconic(mainWindow);
    }

    public static string GetWindowTextSafe(IntPtr hwnd)
    {
        var buffer = new StringBuilder(512);
        IntPtr ignored;
        if (SendMessageTimeout(hwnd, 0x000D, (IntPtr)buffer.Capacity, buffer, 2, 1000, out ignored) == IntPtr.Zero)
            return string.Empty;
        return buffer.ToString();
    }

    private static string GetClassNameSafe(IntPtr hwnd)
    {
        var buffer = new StringBuilder(128);
        GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    public static IntPtr FindVisibleButton(IntPtr window, string name, bool enabled)
    {
        return FindVisibleButton(window, name, enabled, 0);
    }

    public static IntPtr FindVisibleButton(IntPtr window, string name, bool enabled, int skip)
    {
        uint owner;
        if (GetWindowThreadProcessId(window, out owner) == 0) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(window, (child, _) =>
        {
            uint pid;
            if (GetWindowThreadProcessId(child, out pid) == 0 || pid != owner ||
                !IsWindowVisible(child) || (enabled && !IsWindowEnabled(child))) return true;
            if (!GetClassNameSafe(child).StartsWith("WindowsForms10.BUTTON.", StringComparison.OrdinalIgnoreCase)) return true;
            if (GetWindowTextSafe(child) == name && skip-- == 0)
            {
                found = child;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindVisibleEditByParent(IntPtr window, string parentName)
    {
        uint owner;
        if (GetWindowThreadProcessId(window, out owner) == 0) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(window, (child, _) =>
        {
            uint pid;
            if (GetWindowThreadProcessId(child, out pid) == 0 || pid != owner || !IsWindowVisible(child)) return true;
            if (!GetClassNameSafe(child).StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase)) return true;
            IntPtr parent = GetParent(child);
            if (parent != IntPtr.Zero && GetWindowTextSafe(parent) == parentName)
            {
                found = child;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindVisibleComboByText(IntPtr window, string selectedText)
    {
        uint owner;
        if (GetWindowThreadProcessId(window, out owner) == 0) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(window, (child, _) =>
        {
            uint pid;
            if (GetWindowThreadProcessId(child, out pid) == 0 || pid != owner ||
                !IsWindowVisible(child) || !IsWindowEnabled(child)) return true;
            string cls = GetClassNameSafe(child);
            bool isCombo = cls.StartsWith("WindowsForms10.COMBOBOX.", StringComparison.OrdinalIgnoreCase) ||
                (cls.StartsWith("WindowsForms10.Window.", StringComparison.OrdinalIgnoreCase) &&
                 (GetWindowLong(child, -16) & 0x00010000) != 0);
            if (!isCombo) return true;
            if (GetWindowTextSafe(child) == selectedText)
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
        // WinForms ButtonBase (FlatButton, ToggleSwitch) handles BM_CLICK natively.
        IntPtr ignored;
        return SendMessageTimeout(button, 0x00F5, IntPtr.Zero, IntPtr.Zero, 2, 5000, out ignored) != IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    public static bool TabFromEdit(IntPtr edit)
    {
        return PostMessage(edit, 0x0100, (IntPtr)9, (IntPtr)0x000F0001) &&
            PostMessage(edit, 0x0101, (IntPtr)9, new IntPtr(unchecked((int)0xC00F0001)));
    }

    public static string ReadEditText(IntPtr edit) { return GetWindowTextSafe(edit); }

    public static bool SetEditText(IntPtr edit, string value)
    {
        IntPtr ignored;
        return SendMessageTimeout(edit, 0x000C, IntPtr.Zero, value, 2, 5000, out ignored) != IntPtr.Zero; // WM_SETTEXT
    }

    public static bool SetEditAndCommit(IntPtr edit, string value)
    {
        IntPtr ignored;
        if (SendMessageTimeout(edit, 0x000C, IntPtr.Zero, value, 2, 5000, out ignored) == IntPtr.Zero) return false; // WM_SETTEXT
        if (SendMessageTimeout(edit, 0x0100, (IntPtr)0x0D, (IntPtr)0x001C0001, 2, 5000, out ignored) == IntPtr.Zero) return false; // WM_KEYDOWN VK_RETURN
        SendMessageTimeout(edit, 0x0101, (IntPtr)0x0D, new IntPtr(unchecked((int)0xC01C0001)), 2, 5000, out ignored); // WM_KEYUP VK_RETURN
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretRect;
    }

    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    public static bool EditHasFocus(IntPtr edit)
    {
        uint pid;
        uint thread = GetWindowThreadProcessId(edit, out pid);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
        if (thread == 0 || !GetGUIThreadInfo(thread, ref info)) throw new InvalidOperationException("Cannot query edit focus");
        return info.Focus == edit;
    }

    public static bool FocusEditByClick(IntPtr edit)
    {
        IntPtr ignored;
        IntPtr point = (IntPtr)((5 << 16) | 5);
        return SendMessageTimeout(edit, 0x0201, (IntPtr)1, point, 2, 1000, out ignored) != IntPtr.Zero &&
            SendMessageTimeout(edit, 0x0202, IntPtr.Zero, point, 2, 1000, out ignored) != IntPtr.Zero && EditHasFocus(edit);
    }

    public static bool SameCrop(Bitmap idle, Bitmap active, Rectangle crop)
    {
        if (idle.Size != active.Size || crop.Width <= 0 || crop.Height <= 0 ||
            !new Rectangle(Point.Empty, idle.Size).Contains(crop)) return false;
        for (int y = crop.Top; y < crop.Bottom; y++)
            for (int x = crop.Left; x < crop.Right; x++)
                if (idle.GetPixel(x, y).ToArgb() != active.GetPixel(x, y).ToArgb()) return false;
        return true;
    }

    public static int[] GetRgbPixels(Bitmap bmp)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        int[] pixels = new int[w * h];
        int idx = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                pixels[idx++] = bmp.GetPixel(x, y).ToArgb() & 0xFFFFFF;
            }
        }
        return pixels;
    }

    public static bool HoverControl(IntPtr control)
    {
        IntPtr ignored;
        return SendMessageTimeout(control, 0x0200, IntPtr.Zero, (IntPtr)((5 << 16) | 5), 2, 5000, out ignored) != IntPtr.Zero; // WM_MOUSEMOVE
    }

    public static bool SelectComboIndex(IntPtr combo, int index)
    {
        IntPtr selResult;
        if (SendMessageTimeout(combo, 0x014E, (IntPtr)index, IntPtr.Zero, 2, 5000, out selResult) == IntPtr.Zero) return false; // CB_SETCURSEL
        return (int)selResult == index;
    }

    private static int Px(int units, double scale) { return (int)Math.Round(units * scale); }

    private static int ColorDistance(Color a, Color b)
    {
        return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
    }

    private static int CountNonBackground(Bitmap bmp, int x0, int y0, int x1, int y1, Color bg)
    {
        int left = Math.Max(0, x0);
        int top = Math.Max(0, y0);
        int right = Math.Min(bmp.Width - 1, x1);
        int bottom = Math.Min(bmp.Height - 1, y1);
        int count = 0;
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                if (ColorDistance(bmp.GetPixel(x, y), bg) > 24) count++;
            }
        }
        return count;
    }

    // Regression guard for blank service rows on first launch:
    // verifies both Apache and MariaDB cards paint separate service-name AND "Port NNNN" bands + controls, match theme tokens, and quick-action tiles render.
    public static bool VerifyOverviewCardsNotBlank(Bitmap bmp, int clientX, int clientY, int clientW, int clientH,
        double scale, int expectedCardRgb, int expectedPageRgb, out string report)
    {
        int railW = Px(48, scale);
        int padX = Px(10, scale);
        int padY = Px(9, scale);
        int gap = Px(7, scale);
        int cardH = Px(51, scale);
        int cardX = clientX + railW + padX;
        int cardW = Math.Max(100, (clientW - railW) - padX * 2);
        Color expectedCard = Color.FromArgb(expectedCardRgb);
        Color expectedPage = Color.FromArgb(expectedPageRgb);

        int minName = Math.Max(30, (int)Math.Round(45 * scale * scale));
        int minPort = Math.Max(20, (int)Math.Round(30 * scale * scale));
        int minCtrl = Math.Max(60, (int)Math.Round(100 * scale * scale));
        int minTiles = Math.Max(80, (int)Math.Round(120 * scale * scale));

        int[] nameCounts = new int[2];
        int[] portCounts = new int[2];
        int[] ctrlCounts = new int[2];
        int[] bgDiffs = new int[2];
        bool ok = true;

        for (int i = 0; i < 2; i++)
        {
            int cy = clientY + padY + i * (cardH + gap);
            Color sampleBg = bmp.GetPixel(Math.Min(bmp.Width - 1, cardX + Px(6, scale)), Math.Min(bmp.Height - 1, cy + Px(6, scale)));
            bgDiffs[i] = ColorDistance(sampleBg, expectedCard);
            if (bgDiffs[i] > 18) ok = false;

            int textLeft = cardX + Px(46, scale);
            int textRight = Math.Min(cardX + cardW - Px(195, scale), cardX + Px(200, scale));
            if (textRight <= textLeft + 10) textRight = cardX + cardW / 2;
            // Separate regions matching ServerCard.OnPaint: service name (y=10..28) and "Port NNNN" (y=28..43).
            nameCounts[i] = CountNonBackground(bmp, textLeft, cy + Px(9, scale), textRight, cy + Px(26, scale), sampleBg);
            portCounts[i] = CountNonBackground(bmp, textLeft, cy + Px(28, scale), textRight, cy + Px(45, scale), sampleBg);

            int ctrlLeft = Math.Max(textRight, cardX + cardW - Px(195, scale));
            int ctrlRight = cardX + cardW - Px(8, scale);
            ctrlCounts[i] = CountNonBackground(bmp, ctrlLeft, cy + Px(10, scale), ctrlRight, cy + cardH - Px(10, scale), sampleBg);

            if (nameCounts[i] < minName || portCounts[i] < minPort || ctrlCounts[i] < minCtrl) ok = false;
        }

        int tilesTop = clientY + padY + 2 * cardH + gap + Px(27, scale);
        int tilesBottom = tilesTop + Px(54, scale);
        int tilePixels = CountNonBackground(bmp, cardX, tilesTop, cardX + cardW, tilesBottom, expectedPage);
        if (tilePixels < minTiles) ok = false;

        report = string.Format(
            "Apache(name={0}/{1}, port={2}/{3}, ctrl={4}/{5}, bgDiff={6}) MariaDB(name={7}/{1}, port={8}/{3}, ctrl={9}/{5}, bgDiff={10}) Tiles({11}/{12})",
            nameCounts[0], minName, portCounts[0], minPort, ctrlCounts[0], minCtrl, bgDiffs[0],
            nameCounts[1], portCounts[1], ctrlCounts[1], bgDiffs[1], tilePixels, minTiles);
        return ok;
    }
}
'@

$PackageZip = (Resolve-Path -LiteralPath $PackageZip).Path
$WorkDirectory = (New-Item -ItemType Directory -Force -Path $WorkDirectory).FullName
$OutputDirectory = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$registryPath = 'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
$preferenceName = 'AppsUseLightTheme'

$script:stateListener1 = $null
$script:stateListener2 = $null

function Write-LauncherIni(
    [string] $Path,
    [int] $ApachePort,
    [int] $MariaDbPort,
    [string] $RootDirectory,
    [string] $Language,
    [string] $Theme,
    [int] $AutoStart = 1
) {
    $lines = @(
        '[servers]',
        "apache_port=$ApachePort",
        "mariadb_port=$MariaDbPort",
        '',
        '[launcher]',
        "root_directory=$RootDirectory",
        "language=$Language",
        "auto_start=$AutoStart",
        'open_browser=0',
        'start_minimized=0',
        'close_to_tray=1',
        "theme=$Theme",
        ''
    )
    [IO.File]::WriteAllText($Path, ($lines -join "`n"))
}

function Read-IniShared([string] $Path) {
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
        ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try {
        $reader = [IO.StreamReader]::new($fs, [Text.Encoding]::UTF8, $true)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $fs.Dispose() }
}

function Test-IniPatternShared([string] $Path, [string] $Pattern) {
    if (!(Test-Path -LiteralPath $Path)) { return $false }
    try {
        $text = Read-IniShared $Path
    } catch [IO.IOException] {
        return $false
    }
    foreach ($line in ($text -split "`r?`n")) {
        if ($line -match $Pattern) { return $true }
    }
    return $false
}

function Start-PortBlocker([int] $Port) {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $Port)
    $listener.ExclusiveAddressUse = $true
    $listener.Start()
    try {
        $owners = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction Stop |
            Where-Object { $_.OwningProcess -eq $PID })
        if ($owners.Count -eq 0) {
            $actual = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue |
                ForEach-Object { "$($_.LocalAddress):$($_.LocalPort) pid=$($_.OwningProcess)" })
            throw "Port blocker on 127.0.0.1:$Port is not owned by test PID $PID (found: $($actual -join ', '))"
        }
        return $listener
    } catch {
        try { $listener.Stop() } catch {}
        try { if ($null -ne $listener.Server) { $listener.Server.Dispose() } } catch {}
        throw
    }
}

function Stop-PortBlocker([System.Net.Sockets.TcpListener] $Listener) {
    if ($null -ne $Listener) {
        try { $Listener.Stop() } catch {}
        try { if ($null -ne $Listener.Server) { $Listener.Server.Dispose() } } catch {}
    }
}

function Get-ListeningPortSummary([int[]] $Ports) {
    $items = @()
    foreach ($p in $Ports) {
        if ($p -le 0) { continue }
        $conns = @(Get-NetTCPConnection -State Listen -LocalPort $p -ErrorAction SilentlyContinue)
        if ($conns.Count -eq 0) {
            $items += "$p=none"
        } else {
            $desc = ($conns | ForEach-Object { "$($_.LocalAddress):$($_.LocalPort)(pid=$($_.OwningProcess))" }) -join ','
            $items += "$p=$desc"
        }
    }
    return ($items -join '; ')
}

function Save-TimeoutDiagnostics([string] $Tag, [string] $LogPath, [string] $OutDir) {
    $diagDir = Join-Path $OutDir ('diag-' + $Tag)
    [void] (New-Item -ItemType Directory -Path $diagDir -Force)
    if ($LogPath -and (Test-Path -LiteralPath $LogPath)) {
        Copy-Item -LiteralPath $LogPath -Destination (Join-Path $diagDir 'simplewamp.log') -Force
    }
    $netstatPath = Join-Path $diagDir 'netstat-ano.log'
    try {
        $netstatOut = & netstat.exe -ano 2>&1
        [IO.File]::WriteAllLines($netstatPath, [string[]] ($netstatOut | ForEach-Object { [string] $_ }))
    } catch {
        [IO.File]::WriteAllText($netstatPath, "Failed to run netstat -ano: $_`n")
    }
    return $diagDir
}

function Wait-Until(
    [string] $Description,
    [scriptblock] $Condition,
    [int] $Seconds = 30,
    [int] $PollMs = 200,
    [string] $LogPath = '',
    [int[]] $WatchPorts = @(),
    [string] $DiagTag = '',
    [string] $DiagOutputDir = ''
) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nextProgressSec = 10
    do {
        if (& $Condition) { return }
        if ($LogPath -and $watch.Elapsed.TotalSeconds -ge $nextProgressSec) {
            $elapsed = [int][Math]::Floor($watch.Elapsed.TotalSeconds)
            $tail = '(log missing)'
            if (Test-Path -LiteralPath $LogPath) {
                $lines = @(Get-Content -LiteralPath $LogPath -Tail 5 -ErrorAction SilentlyContinue)
                if ($lines.Count -gt 0) { $tail = ($lines -join ' | ') } else { $tail = '(log empty)' }
            }
            $portsInfo = if ($WatchPorts.Count -gt 0) { Get-ListeningPortSummary $WatchPorts } else { '(none)' }
            Write-Host "[wait ${elapsed}s/${Seconds}s] $Description | ports: $portsInfo | log tail: $tail"
            $nextProgressSec += 10
        }
        Start-Sleep -Milliseconds $PollMs
    } while ($watch.Elapsed.TotalSeconds -lt $Seconds)
    $diagNote = ''
    if ($DiagTag -and $DiagOutputDir) {
        $diagDir = Save-TimeoutDiagnostics -Tag $DiagTag -LogPath $LogPath -OutDir $DiagOutputDir
        $diagNote = " (diagnostics saved to $diagDir)"
    }
    throw "Timed out after ${Seconds}s waiting for $Description$diagNote"
}

# Pure-ASCII localized UI labels so Windows PowerShell 5.1 reads this BOM-less script identically to pwsh 7.
function Get-UiLabel([string] $Lang, [string] $Key) {
    $cs = $Lang -eq 'cs'
    switch ($Key) {
        'Overview'    { if ($cs) { 'P' + [char]0x0159 + 'ehled' } else { 'Overview' } }
        'Settings'    { if ($cs) { 'Nastaven' + [char]0x00ED } else { 'Settings' } }
        'About'       { if ($cs) { 'O programu' } else { 'About' } }
        'PhpVersions' { if ($cs) { 'Verze PHP' } else { 'PHP versions' } }
        'ShowPhpErrors' { if ($cs) { 'Zobrazovat chyby PHP' } else { 'Show PHP errors' } }
        'StartMinimized' { if ($cs) { 'Spou' + [char]0x0161 + 't' + [char]0x011B + 't v syst' + [char]0x00E9 + 'mov' + [char]0x00E9 + ' li' + [char]0x0161 + 't' + [char]0x011B } else { 'Start in the system tray' } }
        'MinimizeToTray' { if ($cs) { 'Minimalizovat do syst' + [char]0x00E9 + 'mov' + [char]0x00E9 + ' li' + [char]0x0161 + 'ty' } else { 'Minimize to the system tray' } }
        'CloseToTray' { if ($cs) { 'Zav' + [char]0x00ED + 'rat do syst' + [char]0x00E9 + 'mov' + [char]0x00E9 + ' li' + [char]0x0161 + 'ty' } else { 'Close to the system tray' } }
        'ChangePort'  { if ($cs) { 'Zm' + [char]0x011B + 'nit port' } else { 'Change port' } }
        'OpenLocalhost'  { if ($cs) { 'Otev' + [char]0x0159 + [char]0x00ED + 't localhost' } else { 'Open localhost' } }
        'Dismiss'        { if ($cs) { 'Zav' + [char]0x0159 + [char]0x00ED + 't' } else { 'Dismiss' } }
        'Start'          { if ($cs) { 'Spustit' } else { 'Start' } }
        'Stop'           { if ($cs) { 'Zastavit' } else { 'Stop' } }
        'RestartApache'  { if ($cs) { 'Restartovat Apache' } else { 'Restart Apache' } }
        'RestartMariaDb' { if ($cs) { 'Restartovat MariaDB' } else { 'Restart MariaDB' } }
        'Czech'          { [string][char]0x010C + 'e' + [char]0x0161 + 'tina' }
        default       { throw "Unknown UI label key: $Key" }
    }
}

function Get-FreePorts([int] $Count = 2) {
    $listeners = @()
    try {
        for ($i = 0; $i -lt $Count; $i++) {
            $l = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
            $l.Start()
            $listeners += $l
        }
        return @($listeners | ForEach-Object { $_.LocalEndpoint.Port })
    } finally {
        foreach ($l in $listeners) { $l.Stop() }
    }
}

function Get-HttpText([string] $Url) {
    $req = [Net.HttpWebRequest]::Create($Url)
    $req.Proxy = $null
    $req.Timeout = 8000
    $req.ReadWriteTimeout = 8000
    $resp = $req.GetResponse()
    try {
        if ([int] $resp.StatusCode -ne 200) {
            throw "Expected HTTP 200 from $Url, got $([int] $resp.StatusCode)"
        }
        $reader = [IO.StreamReader]::new($resp.GetResponseStream(), [Text.Encoding]::UTF8)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $resp.Dispose() }
}

function Invoke-Button([IntPtr] $Hwnd, [string] $Name) {
    Wait-Until "visible enabled '$Name' button" { [RealLauncherWindow]::FindVisibleButton($Hwnd, $Name, $true) -ne [IntPtr]::Zero }
    $button = [RealLauncherWindow]::FindVisibleButton($Hwnd, $Name, $true)
    if ($button -eq [IntPtr]::Zero -or ![RealLauncherWindow]::ClickButton($button)) {
        throw "Could not send BM_CLICK to '$Name' (HWND $button)"
    }
    Write-Host "Sent BM_CLICK to '$Name' (HWND $button)"
}

function Set-SettingField([IntPtr] $Hwnd, [string] $ParentName, [string] $Value) {
    Wait-Until "visible field '$ParentName'" { [RealLauncherWindow]::FindVisibleEditByParent($Hwnd, $ParentName) -ne [IntPtr]::Zero }
    $edit = [RealLauncherWindow]::FindVisibleEditByParent($Hwnd, $ParentName)
    if ($edit -eq [IntPtr]::Zero -or ![RealLauncherWindow]::SetEditAndCommit($edit, $Value)) {
        throw "Could not update field '$ParentName' to '$Value' (HWND $edit)"
    }
    Write-Host "Updated field '$ParentName' -> '$Value' (HWND $edit)"
}

function Set-SettingFieldText([IntPtr] $Hwnd, [string] $ParentName, [string] $Value) {
    Wait-Until "visible field '$ParentName'" { [RealLauncherWindow]::FindVisibleEditByParent($Hwnd, $ParentName) -ne [IntPtr]::Zero }
    $edit = [RealLauncherWindow]::FindVisibleEditByParent($Hwnd, $ParentName)
    if ($edit -eq [IntPtr]::Zero -or ![RealLauncherWindow]::SetEditText($edit, $Value)) {
        throw "Could not type into field '$ParentName' (HWND $edit)"
    }
    Write-Host "Typed into field '$ParentName' -> '$Value' (HWND $edit)"
}

function Test-DragPosition($Before, $After, [int] $Dx, [int] $Dy) {
    return ($After.Left -eq ($Before.Left + $Dx) -and $After.Top -eq ($Before.Top + $Dy) -and
        $After.Right -eq ($Before.Right + $Dx) -and $After.Bottom -eq ($Before.Bottom + $Dy))
}

function Test-StableDragPosition($Before, $First, $Second, [int] $Dx, [int] $Dy) {
    return (Test-DragPosition $Before $First $Dx $Dy) -and (Test-DragPosition $Before $Second $Dx $Dy)
}

function Invoke-WindowDragProbe([IntPtr] $Hwnd, [string] $Surface, [int] $X, [int] $Y, [bool] $Draggable) {
    $before = New-Object RealLauncherWindow+Rect
    if (![RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $before)) { throw 'Cannot get initial window bounds for drag' }
    $dx = 28; $dy = 15
    [RealLauncherWindow]::LeftDrag($X, $Y, $dx, $dy)
    # Both kinds of probe wait for mouse-up processing and then check two reads.
    # Do not let a negative probe pass by sampling before a delayed move.
    Start-Sleep -Milliseconds 300
    if ($Draggable) {
        Wait-Until "drag position: $Surface" {
            $after = New-Object RealLauncherWindow+Rect
            [RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $after) -and (Test-DragPosition $before $after $dx $dy)
        } 3
    } else { $dx = 0; $dy = 0 }
    $first = New-Object RealLauncherWindow+Rect
    $second = New-Object RealLauncherWindow+Rect
    if (![RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $first)) { throw "Missing first drag sample from $Surface" }
    Start-Sleep -Milliseconds 100
    if (![RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $second)) { throw "Missing second drag sample from $Surface" }
    if (!(Test-StableDragPosition $before $first $second $dx $dy)) {
        throw "Unexpected settled window position or size from $Surface (draggable=$Draggable)"
    }
    Write-Host "PASS: drag position from $Surface (draggable=$Draggable)"
}

function Get-ControlCenter([IntPtr] $Control) {
    $rect = New-Object RealLauncherWindow+Rect
    if ($Control -eq [IntPtr]::Zero -or ![RealLauncherWindow]::GetWindowRect($Control, [ref] $rect)) {
        throw 'Missing control rectangle for mouse input'
    }
    return @{ X = [int](($rect.Left + $rect.Right) / 2); Y = [int](($rect.Top + $rect.Bottom) / 2) }
}

function Test-PortConfirmGeometry($Field, $Button, [int] $Target, [int] $Gap) {
    return ($Button.Left -eq ($Field.Right + $Gap) -and $Button.Top -eq $Field.Top -and
        $Button.Bottom -eq $Field.Bottom -and ($Button.Right - $Button.Left) -eq $Target -and
        ($Button.Bottom - $Button.Top) -eq $Target)
}

function Assert-PortConfirmNames([IntPtr] $Hwnd, [string] $Expected, [int] $Dpi) {
    foreach ($fieldName in 'ApachePort','MariaDbPort') {
        $edit = [RealLauncherWindow]::FindVisibleEditByParent($Hwnd, $fieldName)
        $button = Find-PortConfirm $Hwnd $edit $Dpi
        $native = [RealLauncherWindow]::GetWindowTextSafe($button)
        $automation = [Windows.Automation.AutomationElement]::FromHandle($button).Current.Name
        if (!(Test-StatusStripName $automation $Expected) -or !(Test-StatusStripName $native $Expected)) {
            throw "Unexpected confirm accessible name for $fieldName`: UIA='$automation', HWND='$native', expected='$Expected'"
        }
    }
}

function Find-PortConfirm([IntPtr] $Hwnd, [IntPtr] $Edit, [int] $Dpi) {
    $field = New-Object RealLauncherWindow+Rect
    if ($Edit -eq [IntPtr]::Zero -or ![RealLauncherWindow]::GetWindowRect([RealLauncherWindow]::GetParent($Edit), [ref] $field)) {
        throw 'Missing port field rectangle'
    }
    $gap = [int][Math]::Round(4 * $Dpi / 100.0)
    $target = [int][Math]::Round(28 * $Dpi / 100.0)
    $left = $field.Right + $gap
    $button = [RealLauncherWindow]::FindVisibleChildByBounds($Hwnd, $left, $field.Top, ($left + $target), $field.Bottom)
    $rect = New-Object RealLauncherWindow+Rect
    if ($button -eq [IntPtr]::Zero -or ![RealLauncherWindow]::GetWindowRect($button, [ref] $rect) -or
        !(Test-PortConfirmGeometry $field $rect $target $gap)) { throw "Invalid port confirmation geometry at $Dpi%" }
    $origin = New-Object RealLauncherWindow+NativePoint
    if (![RealLauncherWindow]::ClientToScreen($Hwnd, [ref] $origin)) { throw 'Missing client origin for port row' }
    Write-Host "Port row $Dpi%: field x=$($field.Left - $origin.X) width=$($field.Right - $field.Left); confirm x=$($rect.Left - $origin.X) width=$target; gap=$gap"
    return $button
}

function Invoke-PortConfirmClick([IntPtr] $Hwnd, [IntPtr] $Edit, [int] $Dpi) {
    $button = Find-PortConfirm $Hwnd $Edit $Dpi
    if (![RealLauncherWindow]::IsWindowEnabled($button)) { throw 'Port confirmation button must be enabled for a valid draft' }
    $point = Get-ControlCenter $button
    [RealLauncherWindow]::LeftDrag($point.X, $point.Y, 0, 0)
}

function Test-MariaDbRestartAndApacheReload([int] $ApacheBefore, [int] $DbBefore, [int] $ReloadsBefore,
    [int] $ApacheAfter, [int] $DbAfter, [int] $ReloadsAfter) {
    return ($ApacheAfter -eq $ApacheBefore -and $DbAfter -eq ($DbBefore + 1) -and $ReloadsAfter -eq ($ReloadsBefore + 1))
}

function Invoke-HoverButton([IntPtr] $Hwnd, [string] $Name) {
    Wait-Until "visible enabled '$Name' button for hover" { [RealLauncherWindow]::FindVisibleButton($Hwnd, $Name, $true) -ne [IntPtr]::Zero }
    $button = [RealLauncherWindow]::FindVisibleButton($Hwnd, $Name, $true)
    if ($button -eq [IntPtr]::Zero -or ![RealLauncherWindow]::HoverControl($button)) {
        throw "Could not send WM_MOUSEMOVE to '$Name' (HWND $button)"
    }
}

function Set-SettingCombo([IntPtr] $Hwnd, [string] $CurrentText, [int] $Index) {
    Wait-Until "visible combo '$CurrentText'" { [RealLauncherWindow]::FindVisibleComboByText($Hwnd, $CurrentText) -ne [IntPtr]::Zero }
    $combo = [RealLauncherWindow]::FindVisibleComboByText($Hwnd, $CurrentText)
    if ($combo -eq [IntPtr]::Zero -or ![RealLauncherWindow]::SelectComboIndex($combo, $Index)) {
        throw "Could not select index $Index on combo '$CurrentText' (HWND $combo)"
    }
    Write-Host "Selected index $Index on combo '$CurrentText' (HWND $combo)"
}

function Test-ComboPopupOutsideRoundedCorner([int] $X, [int] $Y, [int] $Width, [int] $Height, [int] $TestDpi) {
    # Matches ComboPopupForm.UpdateRoundedRegion (DrawHelpers.Px(6, scale) + RoundedRect clamp) plus 1 px AA margin.
    $scale = $TestDpi / 100.0
    $cornerRadius = [double][Math]::Min([int][Math]::Round(6.0 * $scale), [Math]::Min($Width, $Height) / 2.0)
    if ($cornerRadius -le 0.0) { return $false }
    $innerRadius = [Math]::Max(0.0, $cornerRadius - 1.0)
    $px = $X + 0.5
    $py = $Y + 0.5
    $dx = if ($px -lt $cornerRadius) { $cornerRadius - $px } elseif ($px -gt ($Width - $cornerRadius)) { $px - ($Width - $cornerRadius) } else { 0.0 }
    $dy = if ($py -lt $cornerRadius) { $cornerRadius - $py } elseif ($py -gt ($Height - $cornerRadius)) { $py - ($Height - $cornerRadius) } else { 0.0 }
    return ($dx -gt 0.0 -and $dy -gt 0.0 -and (($dx * $dx + $dy * $dy) -gt ($innerRadius * $innerRadius)))
}

function Assert-ComboPopupPixels([int] $Width, [int] $Height, [int[]] $RgbPixels, [bool] $IsDark, [int] $TestDpi, [string] $FileName) {
    if ($Width -le 0 -or $Height -le 0 -or $RgbPixels.Length -ne ($Width * $Height)) {
        throw "Invalid combo popup pixel buffer (${Width}x${Height}, len=$($RgbPixels.Length)): $FileName"
    }
    $cornerCut = [int][Math]::Ceiling(7 * ($TestDpi / 100.0))
    $distinct = [Collections.Generic.HashSet[int]]::new()
    $painted = 0
    $idx = 0
    for ($y = 0; $y -lt $Height; $y++) {
        for ($x = 0; $x -lt $Width; $x++) {
            $rgb = $RgbPixels[$idx]
            $idx++
            if ($rgb -eq 0xFF00FF) {
                $inCorner = ($x -lt $cornerCut -or $x -ge ($Width - $cornerCut)) -and ($y -lt $cornerCut -or $y -ge ($Height - $cornerCut))
                if (!$inCorner) { throw "Unpainted magenta pixel in combo popup at ($x,$y): $FileName" }
                continue
            }
            if ($IsDark) {
                $r = ($rgb -shr 16) -band 0xFF
                $g = ($rgb -shr 8) -band 0xFF
                $b = $rgb -band 0xFF
                if ($r -ge 248 -and $g -ge 248 -and $b -ge 248) {
                    if (Test-ComboPopupOutsideRoundedCorner $x $y $Width $Height $TestDpi) { continue }
                    throw "Near-white pixel ($r,$g,$b) at ($x,$y) in dark combo popup: $FileName"
                }
            }
            $painted++
            [void] $distinct.Add($rgb)
        }
    }
    if ($painted -lt [int]($Width * $Height * 0.85) -or $distinct.Count -lt 2) {
        throw "Combo popup capture incomplete (painted=$painted, colors=$($distinct.Count)): $FileName"
    }
}

function Save-OpenComboPng([IntPtr] $Hwnd, [string] $FileName, [bool] $IsDark, [string] $ComboText = 'System', [int] $TestDpi = 100) {
    $combo = [RealLauncherWindow]::FindVisibleComboByText($Hwnd, $ComboText)
    $popup = [RealLauncherWindow]::OpenComboList($combo, $true)
    try {
        if ($popup -eq [IntPtr]::Zero -or ![RealLauncherWindow]::IsWindowVisible($popup)) { throw "Combo popup did not open for '$ComboText'" }
        $exStyle = [RealLauncherWindow]::GetWindowLong($popup, -20) # GWL_EXSTYLE
        if (($exStyle -band 0x08000000) -eq 0 -or ($exStyle -band 0x00000080) -eq 0 -or ($exStyle -band 0x00080000) -ne 0) {
            throw "Unexpected combo popup ExStyle: 0x$($exStyle.ToString('X8')) (want NOACTIVATE|TOOLWINDOW, no LAYERED)"
        }
        Start-Sleep -Milliseconds 120
        $rect = New-Object RealLauncherWindow+Rect
        if (![RealLauncherWindow]::GetClientRect($popup, [ref] $rect)) { throw 'Missing combo popup rectangle' }
        $bitmap = [Drawing.Bitmap]::new($rect.Right, $rect.Bottom)
        try {
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            $graphics.Clear([Drawing.Color]::Magenta)
            $hdc = $graphics.GetHdc()
            try {
                if (![RealLauncherWindow]::PrintWindow($popup, $hdc, 1)) { throw 'Combo popup capture failed' }
            } finally { $graphics.ReleaseHdc($hdc); $graphics.Dispose() }
            $bitmap.Save($FileName, [Drawing.Imaging.ImageFormat]::Png)
            $rgbPixels = [RealLauncherWindow]::GetRgbPixels($bitmap)
            Assert-ComboPopupPixels $bitmap.Width $bitmap.Height $rgbPixels $IsDark $TestDpi $FileName
        } finally { $bitmap.Dispose() }
    } finally { [void] [RealLauncherWindow]::OpenComboList($combo, $false) }
}

function Get-SettingsControlCrops([IntPtr] $Hwnd) {
    $win = New-Object RealLauncherWindow+Rect
    if (![RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $win)) { throw 'Launcher bounds unavailable' }
    $controls = [ordered]@{
        Theme = [RealLauncherWindow]::FindVisibleComboByText($Hwnd, 'System')
        Language = [RealLauncherWindow]::FindVisibleComboByText($Hwnd, 'English')
        Browse = [RealLauncherWindow]::FindVisibleButton($Hwnd, ('Browse' + [char]0x2026), $true)
    }
    $crops = [ordered]@{}
    foreach ($control in $controls.GetEnumerator()) {
        $rect = New-Object RealLauncherWindow+Rect
        if ($control.Value -eq [IntPtr]::Zero -or ![RealLauncherWindow]::GetWindowRect($control.Value, [ref] $rect)) {
            throw "Idle control '$($control.Key)' or its bounds unavailable"
        }
        $crops[$control.Key] = [Drawing.Rectangle]::FromLTRB(($rect.Left - $win.Left), ($rect.Top - $win.Top),
            ($rect.Right - $win.Left), ($rect.Bottom - $win.Top))
    }
    return $crops
}

function Assert-SettingsCropsUnchanged($Crops, [string] $IdlePath, [string] $ActionPath) {
    $idle = [Drawing.Bitmap]::new($IdlePath)
    try {
        $active = [Drawing.Bitmap]::new($ActionPath)
        try {
            foreach ($crop in $Crops.GetEnumerator()) {
                if (![RealLauncherWindow]::SameCrop($idle, $active, $crop.Value)) {
                    throw "'$($crop.Key)' pixels changed between $IdlePath and $ActionPath"
                }
            }
        } finally { $active.Dispose() }
    } finally { $idle.Dispose() }
    Write-Host "PASS: Theme, Language and Browse crops unchanged in $ActionPath"
}

function Test-TitleTheme([IntPtr] $Hwnd, [bool] $Dark) {
    [int] $actual = -1
    return ([RealLauncherWindow]::DwmGetWindowAttribute($Hwnd, 20, [ref] $actual, 4) -eq 0) -and
        ($actual -eq [int] $Dark)
}

function Test-RailIconTonePixel([int] $R, [int] $G, [int] $B, [string] $Tone) {
    if ($Tone -eq 'red') { return (($R - $G) -gt 50 -and [Math]::Abs($G - $B) -lt 24) }
    if ($Tone -eq 'green') { return (($G - $R) -gt 50 -and ($G - $B) -gt 40) }
    if ($Tone -eq 'amber') { return (($R - $G) -gt 25 -and ($G - $B) -gt 45 -and ($R - $B) -gt 80) }
    throw "Unsupported rail icon tone: $Tone"
}

# Derives the Apache and MariaDB rail status icon rectangles from UiLayout/NavRail constants
# (RailLogicalWidth=48, RailButtonSize=34, RailButtonGap=5, RailTopPad=7, RailIconSize=16, RailIconGap=7, RailBottomPad=9).
function Get-RailStatusIconRects([int] $ClientX, [int] $ClientY, [int] $ClientHeight, [double] $Scale) {
    $px = { param([int]$u) [int][Math]::Round($u * $Scale) }
    $railW = & $px 48
    $btnSz = & $px 34
    $btnGap = & $px 5
    $topPad = & $px 7
    $iconSz = & $px 16
    $iconGap = & $px 7
    $bottomPad = & $px 9
    $buttonsEnd = $topPad + 3 * ($btnSz + $btnGap)
    $ix = [Math]::Max(0, [int][Math]::Floor(($railW - 1 - $iconSz) / 2))
    $dbY = [Math]::Max($buttonsEnd, $ClientHeight - $bottomPad - $iconSz)
    $apacheY = [Math]::Max($buttonsEnd, $dbY - $iconGap - $iconSz)
    $pad = [Math]::Max(1, [int][Math]::Round(2 * $Scale))
    $x0 = $ClientX + [Math]::Max(0, $ix - $pad)
    $x1 = $ClientX + [Math]::Min($railW - 1, $ix + $iconSz + $pad)
    return @{
        Apache = @{
            Left   = $x0
            Right  = $x1
            Top    = $ClientY + [Math]::Max(0, $apacheY - $pad)
            Bottom = $ClientY + [Math]::Min($ClientHeight, $apacheY + $iconSz + $pad)
        }
        Db = @{
            Left   = $x0
            Right  = $x1
            Top    = $ClientY + [Math]::Max(0, $dbY - $pad)
            Bottom = $ClientY + [Math]::Min($ClientHeight, $dbY + $iconSz + $pad)
        }
    }
}

function Measure-RailIconHits([Drawing.Bitmap] $Bitmap, [int] $ClientX, [int] $ClientY, [int] $ClientHeight, [double] $Scale, [string] $Tone) {
    $rects = Get-RailStatusIconRects $ClientX $ClientY $ClientHeight $Scale
    $apacheHits = 0
    $dbHits = 0
    for ($x = $rects.Apache.Left; $x -lt $rects.Apache.Right; $x++) {
        for ($y = $rects.Apache.Top; $y -lt $rects.Apache.Bottom; $y++) {
            $c = $Bitmap.GetPixel($x, $y)
            if (Test-RailIconTonePixel $c.R $c.G $c.B $Tone) { $apacheHits++ }
        }
    }
    for ($x = $rects.Db.Left; $x -lt $rects.Db.Right; $x++) {
        for ($y = $rects.Db.Top; $y -lt $rects.Db.Bottom; $y++) {
            $c = $Bitmap.GetPixel($x, $y)
            if (Test-RailIconTonePixel $c.R $c.G $c.B $Tone) { $dbHits++ }
        }
    }
    return @{ Apache = $apacheHits; Db = $dbHits; Rects = $rects }
}

function Test-RailSampleStable([hashtable] $Previous, [hashtable] $Current, [int] $MinHits = 8) {
    if ($null -eq $Previous -or $null -eq $Current) { return $false }
    return ($Current.Apache -ge $MinHits) -and ($Current.Db -ge $MinHits) -and
        ($Previous.Apache -eq $Current.Apache) -and ($Previous.Db -eq $Current.Db)
}

function Get-RelativeLuminance([double] $R, [double] $G, [double] $B) {
    $channels = @($R, $G, $B) | ForEach-Object {
        $c = $_ / 255.0
        if ($c -le 0.04045) { $c / 12.92 } else { [Math]::Pow(($c + 0.055) / 1.055, 2.4) }
    }
    return 0.2126 * $channels[0] + 0.7152 * $channels[1] + 0.0722 * $channels[2]
}

# Keep the oracle independent of bitmap/HWND capture so its geometry can be replayed.
function Measure-AboutTitleRuns([scriptblock] $ReadRgb, [int] $Left, [int] $Top, [int] $Right,
    [int] $TitleHeight, [int] $TagHeight, [int] $TitleRgb, [int] $MutedRgb) {
    $titleLeft = $Right; $titleRight = $Left - 1; $titleCount = 0
    $versionLeft = $Right; $versionBaseline = -1; $versionCount = 0
    $tagLeft = $Right; $tagCount = 0; $titleBaseline = -1
    $titlePixels = [Collections.Generic.List[object]]::new()
    for ($y = $Top; $y -lt ($Top + $TitleHeight); $y++) {
        for ($x = $Left; $x -lt $Right; $x++) {
            if ((& $ReadRgb $x $y) -eq $TitleRgb) {
                $titleLeft = [Math]::Min($titleLeft, $x)
                $titleRight = [Math]::Max($titleRight, $x)
                $titleCount++
                $titlePixels.Add(@($x, $y))
            }
        }
    }
    # The right-hand WAMP glyphs do not descend; the left-hand 'p' does.
    $capStart = $titleLeft + [int][Math]::Round(($titleRight - $titleLeft) * 0.55)
    foreach ($pixel in $titlePixels) {
        if ($pixel[0] -ge $capStart) { $titleBaseline = [Math]::Max($titleBaseline, $pixel[1]) }
    }
    for ($y = $Top; $y -lt ($Top + $TitleHeight); $y++) {
        for ($x = $titleRight + 1; $x -lt $Right; $x++) {
            if ((& $ReadRgb $x $y) -eq $MutedRgb) {
                $versionLeft = [Math]::Min($x, $versionLeft)
                $versionBaseline = $y
                $versionCount++
            }
        }
    }
    for ($y = $Top + $TitleHeight; $y -lt ($Top + $TitleHeight + $TagHeight); $y++) {
        for ($x = $Left; $x -lt $Right; $x++) {
            if ((& $ReadRgb $x $y) -eq $MutedRgb) {
                $tagLeft = [Math]::Min($x, $tagLeft)
                $tagCount++
            }
        }
    }
    return @{ TitleLeft = $titleLeft; TitleRight = $titleRight; TitleBaseline = $titleBaseline; TitleCount = $titleCount;
        VersionLeft = $versionLeft; VersionBaseline = $versionBaseline; VersionCount = $versionCount;
        TaglineLeft = $tagLeft; TaglineCount = $tagCount }
}

function Test-AboutTitleRuns([hashtable] $Runs) {
    return ($Runs.TitleCount -ge 10 -and $Runs.VersionCount -ge 4 -and $Runs.TaglineCount -ge 4 -and
        $Runs.VersionLeft -gt $Runs.TitleRight -and $Runs.TitleBaseline -ge 0 -and $Runs.VersionBaseline -ge 0 -and
        [Math]::Abs($Runs.TitleLeft - $Runs.TaglineLeft) -le 1 -and
        [Math]::Abs($Runs.TitleBaseline - $Runs.VersionBaseline) -le 1)
}

function Assert-AboutLogoFace([double] $RAvg, [double] $GAvg, [double] $BAvg, [bool] $IsDark, [string] $FileName) {
    $lum = Get-RelativeLuminance $RAvg $GAvg $BAvg
    if ($IsDark) {
        if ($RAvg -gt 45 -or $GAvg -gt 48 -or $BAvg -gt 80 -or $lum -gt 0.032) {
            throw "Dark About logo face unexpectedly light (avg RGB $([int]$RAvg),$([int]$GAvg),$([int]$BAvg), lum $([Math]::Round($lum, 3))) in $FileName"
        }
    } else {
        if ($RAvg -lt 69 -or $RAvg -gt 79 -or $GAvg -lt 84 -or $GAvg -gt 92 -or $BAvg -lt 115 -or $BAvg -gt 125 -or $lum -lt 0.090 -or $lum -gt 0.107) {
            throw "Light About logo middle face outside expected range around #4A5878 (avg RGB $([int]$RAvg),$([int]$GAvg),$([int]$BAvg), lum $([Math]::Round($lum, 3))) in $FileName"
        }
    }
}

function Get-TransientMessageBand([int] $ClientHeight, [double] $Scale, [int] $ExtraLogicalHeight) {
    $px = { param([int]$u) [int][Math]::Round($u * $Scale) }
    $noticePx = if ($ExtraLogicalHeight -gt 0) { & $px $ExtraLogicalHeight } else { 0 }
    $stripBottom = [Math]::Max(0, $ClientHeight - $noticePx)
    $bottomMargin = [Math]::Min((& $px 10), $stripBottom)
    $msgH = [Math]::Min((& $px 17), [Math]::Max(0, $stripBottom - $bottomMargin))
    $y = [Math]::Max(0, $stripBottom - $bottomMargin - $msgH)
    return @{ Top = $y; Bottom = $y + $msgH; StripBottom = $stripBottom; BottomMarginPx = $bottomMargin }
}

function Get-ExpectedFixedClientWidth([int] $ModelWidth, [int] $FrameWidth, [int] $TrackingLimitWidth) {
    if ($FrameWidth -lt 0) {
        throw "Invalid negative non-client frame width: $FrameWidth"
    }
    $modelOuter = $ModelWidth + $FrameWidth
    if ($TrackingLimitWidth -gt 0 -and $modelOuter -gt $TrackingLimitWidth) {
        $clampedW = [Math]::Min($modelOuter, $TrackingLimitWidth) - $FrameWidth
        if ($clampedW -le 0) {
            throw "Invalid clamped client width $clampedW (tracking limit $TrackingLimitWidth, frame $FrameWidth)"
        }
        return @{ Width = $clampedW; Clamped = $true; ModelOuter = $modelOuter }
    }
    return @{ Width = $ModelWidth; Clamped = $false; ModelOuter = $modelOuter }
}

function Assert-FixedClientSize([int] $ActualClientWidth, [int] $ActualClientHeight, [int] $FrameWidth, [int] $ModelWidth, [int] $ModelHeight, [int] $TestDpi, [int] $TrackingLimitWidth, [int] $WorkAreaWidth = 0) {
    $resolved = Get-ExpectedFixedClientWidth $ModelWidth $FrameWidth $TrackingLimitWidth
    $expectedW = $resolved.Width
    if ($resolved.Clamped) {
        $actualOuter = $ActualClientWidth + $FrameWidth
        Write-Host "Fixed client width clamped by runner screen: $ModelWidth -> $expectedW px (model outer $($resolved.ModelOuter), tracking limit $TrackingLimitWidth, work area $WorkAreaWidth, frame $FrameWidth, actual outer width $actualOuter)"
    }
    if ($ActualClientWidth -ne $expectedW -or $ActualClientHeight -ne $ModelHeight) {
        throw "Expected fixed client ${expectedW}x${ModelHeight}, got ${ActualClientWidth}x${ActualClientHeight} for test DPI $TestDpi"
    }
}

# Sample the centre of both horizontal strokes (ignore rounded corners and the inner edit).
function Test-AmberPortBorder([scriptblock] $ReadRgb, [int] $Left, [int] $Top, [int] $Width, [int] $Height, [bool] $IsDark) {
    $model = if ($IsDark) { @{ R = 157; G = 121; B = 61; Backgrounds = @(0x252932, 0x30353F) } }
        else { @{ R = 227; G = 169; B = 58; Backgrounds = @(0xFFFFFF) } }
    $pad = [int][Math]::Floor($Width / 4)
    foreach ($edge in @($Top, ($Top + $Height - 3))) {
        $hits = 0
        for ($x = $Left + $pad; $x -lt $Left + $Width - $pad; $x++) {
            for ($y = $edge; $y -lt $edge + 3; $y++) {
                $rgb = & $ReadRgb $x $y
                $r = $rgb -shr 16; $g = ($rgb -shr 8) -band 255; $b = $rgb -band 255
                $match = $false
                foreach ($background in $model.Backgrounds) {
                    $br = $background -shr 16; $bg = ($background -shr 8) -band 255; $bb = $background -band 255
                    # Derive coverage from the channel with the most contrast. Require the
                    # other channels to agree, not just a loose distance from solid amber.
                    $coverage = if ($IsDark) { ($r - $br) / ($model.R - $br) } else { ($b - $bb) / ($model.B - $bb) }
                    if ($coverage -ge 0.60 -and $coverage -le 1.02 -and
                        [Math]::Abs($r - ($br + ($model.R - $br) * $coverage)) -le 8 -and
                        [Math]::Abs($g - ($bg + ($model.G - $bg) * $coverage)) -le 8 -and
                        [Math]::Abs($b - ($bb + ($model.B - $bb) * $coverage)) -le 8) {
                        $match = $true
                        break
                    }
                }
                if ($match) { $hits++; break }
            }
        }
        if ($hits -lt ($Width - 2 * $pad) / 2) { return $false }
    }
    return $true
}

function Test-StatusStripPixelCount([string] $Tone, [int] $MatchingPixels) {
    if ($Tone -eq 'clear') { return $MatchingPixels -eq 0 }
    return $MatchingPixels -ge 8
}

function Measure-StatusStripPixels([scriptblock] $ReadRgb, [int] $ClientX, [int] $ClientY,
    [int] $ClientWidth, [int] $ClientHeight, [int] $TestDpi, [int] $ExtraLogicalHeight,
    [string] $Tone, [bool] $IsDark, [int] $PageRgb) {
    $scale = $TestDpi / 100.0
    $band = Get-TransientMessageBand $ClientHeight $scale $ExtraLogicalHeight
    $left = $ClientX + [int][Math]::Round(48 * $scale) + [int][Math]::Round(($ClientWidth - 48 * $scale) * 0.25)
    $right = $ClientX + $ClientWidth - [int][Math]::Round(6 * $scale)
    $greenRgb = if ($IsDark) { 0x79E5A0 } else { 0x15803D }
    $redRgb = if ($IsDark) { 0xFF9B9E } else { 0xC62828 }
    $mutedRgb = if ($IsDark) { 0xA9B2C0 } else { 0x5B6577 }
    $hits = 0
    for ($y = $ClientY + $band.Top; $y -lt ($ClientY + $band.Bottom); $y++) {
        for ($x = $left; $x -lt $right; $x++) {
            $rgb = & $ReadRgb $x $y
            $matchesTone = switch ($Tone) {
                'green' { $rgb -eq $greenRgb }
                'red-exact' { $rgb -eq $redRgb }
                'muted' { $rgb -eq $mutedRgb }
                'clear' { $rgb -ne $PageRgb }
                'red' {
                    $r = ($rgb -shr 16) -band 255; $g = ($rgb -shr 8) -band 255; $b = $rgb -band 255
                    ($r - $g) -gt 42 -and [Math]::Abs($g - $b) -lt 24
                }
                'amber' { Test-AmberStatusPixel (($rgb -shr 16) -band 255) (($rgb -shr 8) -band 255) ($rgb -band 255) $IsDark }
                default { throw "Unknown status-strip tone '$Tone'" }
            }
            if ($matchesTone) { $hits++ }
        }
    }
    return $hits
}

function Test-AmberStatusPixel([int] $Red, [int] $Green, [int] $Blue, [bool] $IsDark) {
    if ($IsDark) { return $Red -gt 140 -and ($Red - $Green) -gt 19 -and ($Green - $Blue) -gt 22 }
    return $Red -lt 240 -and ($Red - $Green) -gt 18 -and ($Green - $Blue) -gt 20
}

function Test-LivePortBorder([IntPtr] $Hwnd, [string] $PortField, [bool] $IsDark) {
    $edit = [RealLauncherWindow]::FindVisibleEditByParent($Hwnd, $PortField)
    $outer = New-Object RealLauncherWindow+Rect
    if ($edit -eq [IntPtr]::Zero -or ![RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $outer)) {
        throw "Could not locate visible port field '$PortField'"
    }
    $bitmap = [Drawing.Bitmap]::new($outer.Right - $outer.Left, $outer.Bottom - $outer.Top)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $hdc = $graphics.GetHdc()
        try {
            if (![RealLauncherWindow]::PrintWindow($Hwnd, $hdc, 2)) { throw 'PrintWindow for port field failed' }
        } finally { $graphics.ReleaseHdc($hdc); $graphics.Dispose() }
        return Test-RenderedPortBorder $bitmap $edit $outer $IsDark
    } finally { $bitmap.Dispose() }
}

function Test-RenderedPortBorder($Bitmap, [IntPtr] $Edit, $WindowRect, [bool] $IsDark) {
    $field = New-Object RealLauncherWindow+Rect
    if (![RealLauncherWindow]::GetWindowRect([RealLauncherWindow]::GetParent($Edit), [ref] $field)) {
        throw 'Could not measure port field border'
    }
    $read = { param($x, $y) $Bitmap.GetPixel($x, $y).ToArgb() -band 0xFFFFFF }
    return Test-AmberPortBorder $read ($field.Left - $WindowRect.Left) ($field.Top - $WindowRect.Top) `
        ($field.Right - $field.Left) ($field.Bottom - $field.Top) $IsDark
}

function Get-ShortPortConflictTemplate([string] $Package, [string] $Language) {
    $entry = Get-Content -LiteralPath (Join-Path $Package "app/settings/lang/$Language.ini") -Encoding UTF8 |
        Where-Object { $_.StartsWith('PortConflictShort=') }
    if (@($entry).Count -ne 1) { throw 'Expected one packaged short conflict template' }
    return $entry.Substring('PortConflictShort='.Length)
}

function Format-ExpectedPortConflict([string] $Template, [int] $Port, [string] $Executable, [int] $OwnerId) {
    return [string]::Format([Globalization.CultureInfo]::InvariantCulture, $Template, $Port, $Executable.ToLowerInvariant(), $OwnerId)
}

function Test-StatusStripName([string] $Actual, [string] $Expected) {
    return [string]::Equals($Actual, $Expected, [StringComparison]::Ordinal)
}

function Get-StatusStripReading([IntPtr] $Hwnd, [int] $TestDpi) {
    $client = New-Object RealLauncherWindow+Rect
    $origin = New-Object RealLauncherWindow+NativePoint
    if (![RealLauncherWindow]::GetClientRect($Hwnd, [ref] $client) -or
        ![RealLauncherWindow]::ClientToScreen($Hwnd, [ref] $origin)) { throw 'Cannot locate status strip client area' }
    $scale = $TestDpi / 100.0
    # These feedback scenarios have already dismissed the NoticeBar.
    $band = Get-TransientMessageBand $client.Bottom $scale 0
    $railWidth = [int][Math]::Round(48 * $scale)
    $strip = [RealLauncherWindow]::FindVisibleChildByBounds($Hwnd,
        ($origin.X + $railWidth), ($origin.Y + $band.Top), ($origin.X + $client.Right), ($origin.Y + $band.Bottom))
    if ($strip -eq [IntPtr]::Zero) { throw 'Cannot uniquely locate the status strip HWND' }
    $reading = @{ Hwnd = $strip.ToInt64(); Name = $null; NativeText = [RealLauncherWindow]::GetWindowTextSafe($strip); Error = $null }
    try {
        $element = [Windows.Automation.AutomationElement]::FromHandle($strip)
        if ($null -eq $element) { throw "UI Automation cannot resolve status strip HWND $strip" }
        $name = $element.GetCurrentPropertyValue([Windows.Automation.AutomationElement]::NameProperty, $true)
        if ($name -isnot [string]) { throw "UI Automation Name unavailable for status strip HWND $strip" }
        $reading.Name = $name
    } catch { $reading.Error = $_.Exception.Message }
    return $reading
}

function Write-StatusStripDiagnostic([string] $OutDir, [string] $Tag, [hashtable] $Reading, [string] $Expected, [string] $Failure) {
    $dir = Join-Path $OutDir "diag-$Tag"
    [void] (New-Item -ItemType Directory -Path $dir -Force)
    @{ Reading = $Reading; Expected = $Expected; Failure = $Failure } | ConvertTo-Json -Depth 3 |
        Set-Content -LiteralPath (Join-Path $dir 'status-strip.json') -Encoding UTF8
}

function Test-ForbiddenPortFeedback([hashtable] $Reading, [string] $ForbiddenText) {
    return (Test-StatusStripName $Reading.Name $ForbiddenText) -or (Test-StatusStripName $Reading.NativeText $ForbiddenText)
}

function Wait-PortFeedback([IntPtr] $Hwnd, [string] $PortField, [string] $ExpectedText, [bool] $Busy, [bool] $IsDark,
    [int] $TestDpi, [string] $Tag, [string] $LogPath, [string] $OutDir, [string] $ForbiddenText = '',
    [Diagnostics.Stopwatch] $SinceEdit = $null) {
    $last = @{ Border = $null; ExactText = $null; Reading = $null }
    $wantedName = $ExpectedText
    $seconds = if ($null -ne $SinceEdit) { 2 } else { 10 }
    $pollMs = if ($null -ne $SinceEdit) { 50 } else { 200 }
    try {
        Wait-Until "port feedback $PortField (busy=$Busy) [$Tag]" {
            $last.Reading = Get-StatusStripReading $Hwnd $TestDpi
            if ($ForbiddenText -and (Test-ForbiddenPortFeedback $last.Reading $ForbiddenText)) {
                throw "Unexpected confirmation '$ForbiddenText' for occupied draft [$Tag]"
            }
            $last.ExactText = $null -eq $last.Reading.Error -and (Test-StatusStripName $last.Reading.Name $wantedName)
            if ($null -ne $SinceEdit -and $SinceEdit.ElapsedMilliseconds -gt 2000) {
                throw "Occupied draft did not show its exact conflict within 2 seconds of typing [$Tag]"
            }
            # In the timed probe, poll text without a screenshot until the conflict is visible.
            if ($null -eq $SinceEdit -or $last.ExactText) {
                $last.Border = Test-LivePortBorder $Hwnd $PortField $IsDark
            }
            $last.Border -eq $Busy -and $last.ExactText
        } -Seconds $seconds -PollMs $pollMs -LogPath $LogPath -DiagTag $Tag -DiagOutputDir $OutDir
        if ($null -ne $SinceEdit) { Write-Host "Observed occupied draft without a valid-change confirmation [$Tag]" }
    } catch {
        $failure = $_
        Write-StatusStripDiagnostic $OutDir $Tag $last.Reading $wantedName $failure.Exception.Message
        $diag = Join-Path $OutDir "diag-$Tag"
        $edit = [RealLauncherWindow]::FindVisibleEditByParent($Hwnd, $PortField)
        $actualValue = if ($edit -ne [IntPtr]::Zero) { [RealLauncherWindow]::ReadEditText($edit) } else { '(edit not visible)' }
        $actualName = if ($null -eq $last.Reading) { '(not read)' } else { $last.Reading.Name }
        $summary = "Value='$actualValue'; amber=$($last.Border); exactText=$($last.ExactText); expectedBusy=$Busy; actualName='$actualName'; expectedName='$wantedName'"
        Write-Host $summary
        Set-Content -LiteralPath (Join-Path $diag 'port-feedback.txt') -Value $summary -Encoding UTF8
        try { Save-WindowPng $Hwnd (Join-Path $diag 'window.png') -TestDpi $TestDpi -IsDark $IsDark }
        catch { Write-Host "Could not capture port feedback failure window: $_" }
        throw $failure
    }
}

function Save-WindowPng([IntPtr] $Hwnd, [string] $FileName, [int] $TestDpi = 100, [bool] $IsDark = $false, [int] $ExtraLogicalHeight = 0, [switch] $CheckOverviewCards, [string] $MessageTone = '', [switch] $CheckErrorRail, [string] $CheckRailTone = '', [switch] $CheckAboutLogo, [IntPtr] $RejectedEdit = [IntPtr]::Zero, [IntPtr] $BusyEdit = [IntPtr]::Zero) {
    $rect = New-Object RealLauncherWindow+Rect
    $client = New-Object RealLauncherWindow+Rect
    $origin = New-Object RealLauncherWindow+NativePoint
    $dpi = [RealLauncherWindow]::GetDpiForWindow($Hwnd)
    if (![RealLauncherWindow]::IsWindowVisible($Hwnd) -or [RealLauncherWindow]::IsIconic($Hwnd) -or
        ![RealLauncherWindow]::GetWindowRect($Hwnd, [ref] $rect) -or
        ![RealLauncherWindow]::GetClientRect($Hwnd, [ref] $client) -or
        ![RealLauncherWindow]::ClientToScreen($Hwnd, [ref] $origin)) {
        throw "Expected a visible, non-minimized real window (HWND $Hwnd, DPI $dpi)"
    }
    $scale = $TestDpi / 100.0
    $expectedH = [int][Math]::Round((289 + $ExtraLogicalHeight) * $scale)
    $expectedW = [int][Math]::Round(507 * $scale)
    $style = [RealLauncherWindow]::GetWindowLong($Hwnd, -16) # GWL_STYLE
    if (($style -band 0x00050000) -ne 0 -or ($style -band 0x00020000) -eq 0) {
        throw 'Expected no WS_THICKFRAME or WS_MAXIMIZEBOX, and WS_MINIMIZEBOX set'
    }
    # Use the measured non-client frame (including invisible borders) rather than estimating it at the simulated DPI.
    # WinForms Form.SetBoundsCore clamps only when the model outer width exceeds the OS tracking limit (SM_CXMAXTRACK).
    $outerWidth = $rect.Right - $rect.Left
    $frameWidth = $outerWidth - $client.Right
    $trackWidth = [System.Windows.Forms.SystemInformation]::MaxWindowTrackSize.Width
    $workWidth = if ($null -ne [System.Windows.Forms.Screen]::PrimaryScreen) { [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Width } else { 0 }
    Assert-FixedClientSize $client.Right $client.Bottom $frameWidth $expectedW $expectedH $TestDpi $trackWidth $workWidth
    $railTone = if ($CheckRailTone) { $CheckRailTone } elseif ($CheckErrorRail) { 'red' } else { '' }
    $clientX = $origin.X - $rect.Left
    $clientY = $origin.Y - $rect.Top
    $bitmap = [Drawing.Bitmap]::new($rect.Right - $rect.Left, $rect.Bottom - $rect.Top)
    try {
        $railSample = $null
        $railPolls = 0
        $railWatch = [Diagnostics.Stopwatch]::StartNew()
        $prevRail = $null
        while ($true) {
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            $hdc = $graphics.GetHdc()
            try {
                if (![RealLauncherWindow]::PrintWindow($Hwnd, $hdc, 2)) { throw 'PrintWindow(PW_RENDERFULLCONTENT) failed' }
            } finally { $graphics.ReleaseHdc($hdc); $graphics.Dispose() }
            if (!$railTone) { break }
            $railPolls++
            $railSample = Measure-RailIconHits $bitmap $clientX $clientY $client.Bottom $scale $railTone
            if (Test-RailSampleStable $prevRail $railSample 8) { break }
            if ($railWatch.ElapsedMilliseconds -ge 2500) { break }
            $prevRail = $railSample
            Start-Sleep -Milliseconds 80
        }
        $colors = [Collections.Generic.HashSet[int]]::new()
        for ($x = 40; $x -lt $bitmap.Width - 40; $x += 7) {
            for ($y = 50; $y -lt $bitmap.Height - 40; $y += 7) {
                [void] $colors.Add($bitmap.GetPixel($x, $y).ToArgb())
            }
        }
        if ($colors.Count -lt 3) { throw 'PrintWindow returned a blank launcher client area' }
        $barRgb = if ($IsDark) { 0x21252C } else { 0xFFFFFF }
        $pageRgb = if ($IsDark) { 0x262A32 } else { 0xF1F4F8 }
        $railX = $clientX + [int][Math]::Round(4 * $scale)
        $railBottomY = $clientY + $client.Bottom - [int][Math]::Round(4 * $scale)
        if (($bitmap.GetPixel($railX, $railBottomY).ToArgb() -band 0xFFFFFF) -ne $barRgb) {
            throw 'Left navigation rail does not reach the bottom of the client area'
        }
        $contentBottomX = $clientX + $client.Right - [int][Math]::Round(4 * $scale)
        $contentBottomY = $clientY + $client.Bottom - [int][Math]::Round(4 * $scale)
        if ($ExtraLogicalHeight -eq 0 -and (($bitmap.GetPixel($contentBottomX, $contentBottomY).ToArgb() -band 0xFFFFFF) -ne $pageRgb)) {
            throw 'Bottom-right content area did not paint the page background (unexpected bottom bar)'
        }
        $bitmap.Save($FileName, [Drawing.Imaging.ImageFormat]::Png)
        if ($RejectedEdit -ne [IntPtr]::Zero) {
            $field = New-Object RealLauncherWindow+Rect
            if (![RealLauncherWindow]::GetWindowRect([RealLauncherWindow]::GetParent($RejectedEdit), [ref] $field)) {
                throw 'Rejected field bounds unavailable'
            }
            $borderX = [int](($field.Left + $field.Right) / 2) - $rect.Left
            $borderY = $field.Top - $rect.Top
            $redBorder = 0
            for ($dy = 0; $dy -lt [Math]::Ceiling(3 * $scale); $dy++) {
                for ($dx = -10; $dx -le 10; $dx++) {
                    $c = $bitmap.GetPixel($borderX + $dx, $borderY + $dy)
                    # At 100% the 1.5 px antialiased stroke has no exact theme-red pixels.
                    if (($c.R - $c.G) -gt 50 -and [Math]::Abs($c.G - $c.B) -lt 14) { $redBorder++ }
                }
            }
            if ($redBorder -lt 8) { throw "Rejected edit has no red border in $FileName ($redBorder pixels)" }
        }
        $railInfo = ''
        if ($railTone) {
            $apacheHits = $railSample.Apache
            $dbHits = $railSample.Db
            $railInfo = " | rail[$railTone]: apache=$apacheHits, db=$dbHits (polls=$railPolls)"
            if ($apacheHits -lt 8 -or $dbHits -lt 8) {
                throw "$railTone rail status icons not painted in $FileName (apache=$apacheHits, db=$dbHits, polls=$railPolls)"
            }
        }
        if ($MessageTone) {
            $readRgb = { param($x, $y) $bitmap.GetPixel($x, $y).ToArgb() -band 0xFFFFFF }
            $statusPixels = Measure-StatusStripPixels $readRgb $clientX $clientY $client.Right $client.Bottom `
                $TestDpi $ExtraLogicalHeight $MessageTone $IsDark $pageRgb
            $band = Get-TransientMessageBand $client.Bottom $scale $ExtraLogicalHeight
            $msgBottom = $clientY + $band.Bottom
            $msgLeft = $clientX + [int][Math]::Round(48 * $scale) + [int][Math]::Round(($client.Right - 48 * $scale) * 0.25)
            $msgRight = $clientX + $client.Right - [int][Math]::Round(6 * $scale)
            if (!(Test-StatusStripPixelCount $MessageTone $statusPixels)) {
                throw "Unexpected bottom status pixels ($statusPixels for '$MessageTone') in $FileName"
            }
            # Bottom margin below the bottom-anchored transient message must remain clean page background.
            $marginBottom = $clientY + $band.StripBottom
            $marginPixels = 0
            for ($y = $msgBottom; $y -lt $marginBottom; $y++) {
                for ($x = $msgLeft; $x -lt $msgRight; $x++) {
                    if (($bitmap.GetPixel($x, $y).ToArgb() -band 0xFFFFFF) -ne $pageRgb) { $marginPixels++ }
                }
            }
            if ($marginPixels -ne 0) {
                throw "Expected clean bottom margin below transient message ($marginPixels non-background pixels) in $FileName"
            }
        }
        if ($BusyEdit -ne [IntPtr]::Zero -and !(Test-RenderedPortBorder $bitmap $BusyEdit $rect $IsDark)) {
            throw "Expected an amber port border in $FileName"
        }
        if ($CheckAboutLogo) {
            $logoSz = [int][Math]::Round(46 * $scale)
            $logoX = $clientX + [int][Math]::Round((48 + 10 + 12) * $scale)
            $logoY = $clientY + [int][Math]::Round((9 + 9) * $scale)
            $cx = $logoX + [int][Math]::Floor($logoSz * 0.50)
            $cy = $logoY + [int][Math]::Round($logoSz * 0.52)
            $rSum = 0; $gSum = 0; $bSum = 0; $n = 0
            for ($dy = -1; $dy -le 1; $dy++) {
                for ($dx = -1; $dx -le 1; $dx++) {
                    $c = $bitmap.GetPixel($cx + $dx, $cy + $dy)
                    $rSum += $c.R; $gSum += $c.G; $bSum += $c.B; $n++
                }
            }
            $rAvg = $rSum / $n; $gAvg = $gSum / $n; $bAvg = $bSum / $n
            Assert-AboutLogoFace $rAvg $gAvg $bAvg $IsDark $FileName

            # Both runs must occupy the title row; the tagline starts below this band.
            $titleX = $logoX + $logoSz + [int][Math]::Round(12 * $scale)
            $titleH = [int][Math]::Round(22 * $scale)
            $tagH = [int][Math]::Round(16 * $scale)
            $titleY = $clientY + [int][Math]::Round(9 * $scale) +
                [int][Math]::Floor(([Math]::Round(65 * $scale) - $titleH - $tagH) / 2)
            $titleRgb = if ($IsDark) { 0xECEFF4 } else { 0x1B2230 }
            $mutedRgb = if ($IsDark) { 0xA9B2C0 } else { 0x5B6577 }
            $titleLimit = [Math]::Min($bitmap.Width, $titleX + [int][Math]::Round(245 * $scale))
            $read = { param($x, $y) $bitmap.GetPixel($x, $y).ToArgb() -band 0xFFFFFF }
            $runs = Measure-AboutTitleRuns $read $titleX $titleY $titleLimit $titleH $tagH $titleRgb $mutedRgb
            if (!(Test-AboutTitleRuns $runs)) {
                throw "Expected aligned About title, version baseline and tagline in $FileName`: $($runs | ConvertTo-Json -Compress)"
            }
        }
        $cardInfo = ''
        if ($CheckOverviewCards) {
            $clientOffsetX = $origin.X - $rect.Left
            $clientOffsetY = $origin.Y - $rect.Top
            # Exact UiTheme.cs tokens: Light card=#FFFFFF, page=#F1F4F8; Dark "Stredni" card=#30353F, page=#262A32.
            $cardRgb = if ($IsDark) { [int]0x30353F } else { [int]0xFFFFFF }
            $pageRgb = if ($IsDark) { [int]0x262A32 } else { [int]0xF1F4F8 }
            $report = ''
            $cardsOk = [RealLauncherWindow]::VerifyOverviewCardsNotBlank($bitmap, $clientOffsetX, $clientOffsetY,
                $client.Right, $client.Bottom, $scale, $cardRgb, $pageRgb, [ref] $report)
            $cardInfo = " | cards: $report"
            if (!$cardsOk) { throw "Blank or misthemed server cards detected in $FileName`: $report" }
        }
        Write-Host "Captured $FileName (osDpi=$dpi, testDpi=$TestDpi, win=$($bitmap.Width)x$($bitmap.Height), client=$($client.Right)x$($client.Bottom), HWND $Hwnd$cardInfo$railInfo)"
    } finally { $bitmap.Dispose() }
}

function Assert-OverviewLabelPixels([scriptblock] $ReadRgb, [int] $Left, [int] $Top, [int] $Width, [int] $Height, [int] $TextRgb, [int[]] $TileRgb) {
    $textHits = 0
    for ($y = $Top; $y -lt $Top + $Height; $y++) {
        $tileHits = 0
        for ($x = $Left; $x -lt $Left + $Width; $x++) {
            $rgb = & $ReadRgb $x $y
            if ($rgb -eq $TextRgb) { $textHits++ }
            if ($rgb -in $TileRgb) { $tileHits++ }
        }
        if ($tileHits -ge $Width / 2) { throw "Tile background overlaps the Quick actions label at row $y" }
    }
    if ($textHits -lt 4) { throw "Quick actions label missing at its normal position ($textHits text pixels)" }
}

function Save-ClearedOverviewPng([IntPtr] $Hwnd, [string] $StartLabel, [string] $TileLabel, [string] $FileName, [int] $TestDpi, [bool] $IsDark) {
    $start1 = [RealLauncherWindow]::FindVisibleButton($Hwnd, $StartLabel, $true)
    $start2 = [RealLauncherWindow]::FindVisibleButton($Hwnd, $StartLabel, $true, 1)
    $tile = [RealLauncherWindow]::FindVisibleButton($Hwnd, $TileLabel, $false)
    $card1 = New-Object RealLauncherWindow+Rect
    $card2 = New-Object RealLauncherWindow+Rect
    $tileRect = New-Object RealLauncherWindow+Rect
    $client = New-Object RealLauncherWindow+Rect
    $origin = New-Object RealLauncherWindow+NativePoint
    if ($start1 -eq [IntPtr]::Zero -or $start2 -eq [IntPtr]::Zero -or $tile -eq [IntPtr]::Zero -or
        ![RealLauncherWindow]::GetWindowRect([RealLauncherWindow]::GetParent($start1), [ref] $card1) -or
        ![RealLauncherWindow]::GetWindowRect([RealLauncherWindow]::GetParent($start2), [ref] $card2) -or
        ![RealLauncherWindow]::GetWindowRect($tile, [ref] $tileRect) -or
        ![RealLauncherWindow]::GetClientRect($Hwnd, [ref] $client) -or
        ![RealLauncherWindow]::ClientToScreen($Hwnd, [ref] $origin)) { throw 'Cannot locate cleared Overview controls' }
    $scale = $TestDpi / 100.0
    # Anchor to the lower card's actual bottom, independently of the tile position.
    $labelTop = [Math]::Max($card1.Bottom, $card2.Bottom) + [int][Math]::Round(10 * $scale)
    $labelHeight = [int][Math]::Round(17 * $scale)
    if ($tileRect.Top -ne $labelTop + $labelHeight) { throw 'Tile is not below the cleared Overview label strip' }
    $bitmap = [Drawing.Bitmap]::new($client.Right, $client.Bottom)
    try {
        # Read already displayed pixels. PrintWindow would ask WinForms to paint again and hide the regression.
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        try { $graphics.CopyFromScreen($origin.X, $origin.Y, 0, 0, $bitmap.Size) }
        finally { $graphics.Dispose() }
        $bitmap.Save($FileName, [Drawing.Imaging.ImageFormat]::Png)
        $read = { param($x, $y) $bitmap.GetPixel($x, $y).ToArgb() -band 0xFFFFFF }
        $textRgb = if ($IsDark) { 0xA9B2C0 } else { 0x5B6577 }
        $tileRgb = if ($IsDark) { @(0x30353F, 0x3A414D, 0x444B58) } else { @(0xFFFFFF, 0xF4F6FA, 0xD5DCE6) }
        Assert-OverviewLabelPixels $read ($tileRect.Left - $origin.X) ($labelTop - $origin.Y) `
            ($tileRect.Right - $tileRect.Left) $labelHeight $textRgb $tileRgb
    } finally { $bitmap.Dispose() }
}

function Get-ServerStartLines([string] $LauncherLog) {
    return @(Select-String -LiteralPath $LauncherLog -Pattern ' (Apache|MariaDB): (started PID|signaled ap\d+_restart)' |
        ForEach-Object { $_.Line })
}

function Assert-MariaDbRestartLog([string[]] $LinesBefore, [string[]] $LinesAfter, [int] $ExpectedDbPort) {
    if ($LinesAfter.Count -le $LinesBefore.Count) {
        throw 'Launcher log did not record any new lines during MariaDB restart'
    }
    $apacheBefore = @($LinesBefore | Where-Object { $_ -match ' Apache: started PID (\d+), port \d+' })
    $apacheAfter = @($LinesAfter | Where-Object { $_ -match ' Apache: started PID (\d+), port \d+' })
    if ($apacheBefore.Count -eq 0 -or $apacheAfter.Count -eq 0) {
        throw 'Launcher log is missing Apache start PID lines'
    }
    $apachePidBefore = [regex]::Match($apacheBefore[-1], ' Apache: started PID (\d+),').Groups[1].Value
    $apachePidAfter = [regex]::Match($apacheAfter[-1], ' Apache: started PID (\d+),').Groups[1].Value
    if ($apachePidBefore -ne $apachePidAfter) {
        throw "Restart MariaDB changed Apache PID ($apachePidBefore -> $apachePidAfter)"
    }
    $delta = @($LinesAfter[$LinesBefore.Count..($LinesAfter.Count - 1)])
    $apacheDelta = @($delta | Where-Object { $_ -match ' Apache:' })
    if ($apacheDelta.Count -gt 0) {
        throw "Restart MariaDB unexpectedly touched Apache: $($apacheDelta -join ' | ')"
    }
    $dbBefore = @($LinesBefore | Where-Object { $_ -match ' MariaDB: started PID (\d+), port \d+' })
    if ($dbBefore.Count -eq 0) {
        throw 'Launcher log is missing initial MariaDB start PID line'
    }
    $dbDeltaStarts = @($delta | Where-Object { $_ -match ' MariaDB: started PID (\d+), port (\d+)' })
    if ($dbDeltaStarts.Count -ne 1) {
        throw "Expected exactly 1 new MariaDB start during restart, got $($dbDeltaStarts.Count)"
    }
    $dbPidBefore = [regex]::Match($dbBefore[-1], ' MariaDB: started PID (\d+),').Groups[1].Value
    $dbStartMatch = [regex]::Match($dbDeltaStarts[0], ' MariaDB: started PID (\d+), port (\d+)')
    $dbPidAfter = $dbStartMatch.Groups[1].Value
    $dbPortAfter = [int] $dbStartMatch.Groups[2].Value
    if ($dbPortAfter -ne $ExpectedDbPort) {
        throw "MariaDB restarted on port $dbPortAfter instead of $ExpectedDbPort"
    }
    if ($dbPidAfter -eq $dbPidBefore) {
        throw "MariaDB PID did not change across restart (stayed $dbPidBefore)"
    }
    if (@($delta | Where-Object { $_ -match ' MariaDB: restarting\s*$' }).Count -lt 1) {
        throw 'Launcher log did not record MariaDB: restarting'
    }
    if (@($delta | Where-Object { $_ -match ' MariaDB: stopped gracefully\s*$' }).Count -lt 1) {
        throw 'MariaDB did not log a graceful stop during restart'
    }
    if (@($delta | Where-Object { $_ -like "*MariaDB: ready on 127.0.0.1:$ExpectedDbPort*" }).Count -lt 1) {
        throw "MariaDB did not log ready on 127.0.0.1:$ExpectedDbPort after restart"
    }
    return @{
        ApachePid = $apachePidAfter
        OldMariaDbPid = $dbPidBefore
        NewMariaDbPid = $dbPidAfter
    }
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
$oldTestDpi = $env:SIMPLEWAMP_TEST_DPI
$failures = [Collections.Generic.List[string]]::new()
# Shared scenario matrix; the inventory does not depend on which saves ran.
$themes = 'light','dark'
$languages = 'en','cs'
$pageDpis = 100,125,150,200
$aboutDpis = 100,150,200
$langDropdownDpis = 100,150
$stateDpis = 100,150
$dualConflictDpi = 100
$clearedOverviewLanguage = 'en'
$livePortLanguage = 'en'
$livePortDpi = 100
$notice200Cases = @(@{ Theme = 'light'; Lang = 'cs' }, @{ Theme = 'dark'; Lang = 'en' })
$afterApplyPng = 'after-apply-light-100-en.png'
$cropsPngs = @{
    BeforeToggle = 'after-apply-crops-before-toggle-light-100-en.png'
    AfterToggle = 'after-apply-crops-after-toggle-light-100-en.png'
    BeforeApacheRestart = 'after-apply-crops-before-apache-restart-light-100-en.png'
    ApacheRestart = 'after-apply-crops-apache-restarting-light-100-en.png'
}

function Get-PortConfirmPng([string] $Theme, [int] $Dpi) { return "settings-port-confirm-$Theme-$Dpi.png" }

function Get-PortFeedbackStatusPng([string] $Tag, [bool] $SavedConflict) {
    if ($SavedConflict) { return "state-status-saved-conflict-$Tag.png" }
    return "state-status-cleared-$Tag.png"
}

function Get-ExpectedRealWindowPngs {
    $stateKinds = 'notice','notice-settings','status-applied','conflict','focus',
        'invalid-port','reverted-port','reverted-root','status-confirmed-port','status-restarting'
    foreach ($theme in $themes) {
        foreach ($lang in $languages) {
            foreach ($dpi in $pageDpis) {
                $tag = "$theme-$dpi-$lang"
                "first-start-$tag.png"
                "settings-$tag.png"
                if ($dpi -in $aboutDpis) {
                    "about-$tag.png"
                    "php-$tag.png"
                    "dropdown-$tag.png"
                }
                if ($dpi -in $langDropdownDpis) {
                    "dropdown-lang-$tag.png"
                }
                if ($dpi -in $stateDpis) {
                    "overview-restart-$tag.png"
                }
            }
            "state-error-rail-$theme-$dualConflictDpi-$lang.png"
            if ($lang -eq $clearedOverviewLanguage -and $dualConflictDpi -in $stateDpis) {
                "overview-after-conflict-cleared-$theme-$dualConflictDpi.png"
            }
            foreach ($dpi in $stateDpis) {
                $tag = "$theme-$dpi-$lang"
                foreach ($kind in $stateKinds) { "state-$kind-$tag.png" }
                if ($lang -eq $livePortLanguage -and $dpi -eq $livePortDpi) {
                    Get-PortFeedbackStatusPng $tag $true
                    Get-PortFeedbackStatusPng $tag $false
                    "settings-port-busy-$theme-$dpi.png"
                    Get-PortConfirmPng $theme $dpi
                }
            }
        }
    }
    $afterApplyPng
    $cropsPngs.Values
    foreach ($spec in $notice200Cases) { "state-notice-settings-$($spec.Theme)-200-$($spec.Lang).png" }
}

function Assert-RealWindowPngInventory([string] $Directory) {
    $wanted = @(Get-ExpectedRealWindowPngs)
    $actual = @(Get-ChildItem -LiteralPath $Directory -Filter '*.png' -File | ForEach-Object { $_.Name })
    $missing = @($wanted | Where-Object { $_ -cnotin $actual } | Sort-Object)
    $unexpected = @($actual | Where-Object { $_ -cnotin $wanted } | Sort-Object)
    if ($missing.Count -or $unexpected.Count -or $actual.Count -ne $wanted.Count) {
        throw "Expected $($wanted.Count) real-window PNGs, got $($actual.Count). Missing: [$($missing -join ', ')]. Unexpected: [$($unexpected -join ', ')]."
    }
    $breakdown = foreach ($group in 'first-start','overview-restart','Settings','About','php','dropdown','after-apply','state') {
        $count = @($wanted | Where-Object { $_ -like "$group-*" }).Count
        $label = if ($group -eq 'state') { 'states' } else { $group }
        "$count $label"
    }
    Write-Host "PASS: captured and verified all $($actual.Count) real-window PNGs ($($breakdown -join ' + '))"
}
function Test-ApacheStoppedSinceStart([string[]] $Lines) {
    $transitions = @($Lines | Where-Object { $_ -match ' Apache: (started PID |stopped gracefully\s*$)' })
    return (@($transitions -match ' Apache: started PID ').Count -gt 0) -and
        ($transitions[-1] -match ' Apache: stopped gracefully\s*$')
}

function Test-MinimizeWindowState([string] $Expected, [bool] $Visible, [bool] $Iconic, [bool] $ToolWindow) {
    switch ($Expected) {
        'tray' { return !$Visible -and !$Iconic }
        'taskbar' { return $Visible -and $Iconic -and !$ToolWindow }
        'restored' { return $Visible -and !$Iconic }
        default { throw "Unknown expected window state: $Expected" }
    }
}

function Test-LauncherMinimizeState([IntPtr] $Hwnd, [string] $Expected) {
    $toolWindow = ([RealLauncherWindow]::GetWindowLong($Hwnd, -20) -band 0x80) -ne 0 # WS_EX_TOOLWINDOW
    return Test-MinimizeWindowState $Expected ([RealLauncherWindow]::IsWindowVisible($Hwnd)) ([RealLauncherWindow]::IsIconic($Hwnd)) $toolWindow
}

function Test-RevertedPort([bool] $HasFocus, [string] $Actual, [int] $Saved) {
    return !$HasFocus -and $Actual -eq [string] $Saved
}

function Test-LauncherConfigAbsent([string[]] $Names) {
    return 'SimpleWAMP.exe.config' -notin $Names
}

try {
    # Part A: Real-window first-start evidence across DPI 100/125/150/200 x light/dark x en/cs + non-blank card verification.
    $matrixDest = Join-Path $WorkDirectory 'real-matrix'
    Expand-Archive -LiteralPath $PackageZip -DestinationPath $matrixDest
    $matrixFolder = Join-Path $matrixDest ([IO.Path]::GetFileNameWithoutExtension($PackageZip))
    if (!(Test-LauncherConfigAbsent @(Get-ChildItem -LiteralPath $matrixFolder -Force -Name))) {
        throw 'Package must not contain SimpleWAMP.exe.config'
    }
    $matrixIni = Join-Path $matrixFolder 'app/settings/simplewamp.ini'
    $matrixLog = Join-Path $matrixFolder 'app/logs/simplewamp.log'

    foreach ($theme in $themes) {
        $isDark = $theme -eq 'dark'
        $registry.SetValue($preferenceName, [int] (!$isDark), [Microsoft.Win32.RegistryValueKind]::DWord)
        foreach ($lang in $languages) {
            foreach ($dpi in $pageDpis) {
                $tag = "$theme-$dpi-$lang"
                $exitId = [Guid]::NewGuid().ToString('N')
                $signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
                $proc = $null
                try {
                    if (Test-Path -LiteralPath $matrixLog) { Remove-Item -LiteralPath $matrixLog -Force }
                    $ports = @(Get-FreePorts 2)
                    Write-LauncherIni -Path $matrixIni -ApachePort $ports[0] -MariaDbPort $ports[1] `
                        -RootDirectory '{path}/root' -Language $lang -Theme 'system'
                    $env:SIMPLEWAMP_TEST_DPI = [string] $dpi
                    $proc = Start-Process -FilePath (Join-Path $matrixFolder 'SimpleWAMP.exe') -WorkingDirectory $matrixFolder `
                        -ArgumentList @('--ci-exit-event', $exitId) -PassThru
                    Wait-Until "first-start launcher [$tag] and both servers" {
                        $proc.Refresh()
                        if ($proc.HasExited) { throw "Launcher exited prematurely during first-start [$tag] (exit $($proc.ExitCode))" }
                        $proc.MainWindowHandle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $matrixLog) -and
                            (Select-String -LiteralPath $matrixLog -SimpleMatch "Apache: ready on 127.0.0.1:$($ports[0])" -Quiet) -and
                            (Select-String -LiteralPath $matrixLog -SimpleMatch "MariaDB: ready on 127.0.0.1:$($ports[1])" -Quiet)
                    } 60
                    $hwnd = $proc.MainWindowHandle
                    if (!(Test-TitleTheme $hwnd $isDark)) { throw "DWM title bar theme at first start [$tag] is not $theme" }
                    $scaleText = [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:0.00}', ($dpi / 100.0))
                    if (!(Select-String -LiteralPath $matrixLog -SimpleMatch "First render scale: $scaleText" -Quiet)) {
                        throw "Launcher log did not record expected First render scale: $scaleText [$tag]"
                    }
                    $restartApacheBtn = Get-UiLabel $lang 'RestartApache'
                    $restartMariaDbBtn = Get-UiLabel $lang 'RestartMariaDb'
                    Wait-Until "both restart buttons visible [$tag]" {
                        ([RealLauncherWindow]::FindVisibleButton($hwnd, $restartApacheBtn, $true) -ne [IntPtr]::Zero) -and
                        ([RealLauncherWindow]::FindVisibleButton($hwnd, $restartMariaDbBtn, $true) -ne [IntPtr]::Zero)
                    } 15
                    $outFile = Join-Path $OutputDirectory "first-start-$tag.png"
                    Save-WindowPng $hwnd $outFile -TestDpi $dpi -IsDark $isDark -CheckOverviewCards -CheckRailTone 'green'
                    if ($dpi -in $stateDpis) {
                        $restartOverviewFile = Join-Path $OutputDirectory "overview-restart-$tag.png"
                        Save-WindowPng $hwnd $restartOverviewFile -TestDpi $dpi -IsDark $isDark -CheckOverviewCards -CheckRailTone 'green'
                    }

                    $settingsNav = Get-UiLabel $lang 'Settings'
                    $closeSwitch = Get-UiLabel $lang 'CloseToTray'
                    $aboutNav = Get-UiLabel $lang 'About'

                    $checkDrag = $theme -eq 'light' -and $dpi -eq 100 -and $lang -eq 'en'
                    if ($checkDrag) {
                        $start = New-Object RealLauncherWindow+NativePoint
                        $start.X = 52; $start.Y = 4 # Overview background, outside the cards and rail.
                        if (![RealLauncherWindow]::ClientToScreen($hwnd, [ref] $start)) { throw 'Missing Overview client origin' }
                        Invoke-WindowDragProbe $hwnd 'Overview background' $start.X $start.Y $true
                    }
                    Invoke-Button $hwnd $settingsNav
                    Wait-Until "Settings page [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero }
                    foreach ($key in 'StartMinimized', 'MinimizeToTray', 'CloseToTray') {
                        $label = Get-UiLabel $lang $key
                        if ([RealLauncherWindow]::FindVisibleButton($hwnd, $label, $true) -eq [IntPtr]::Zero) {
                            throw "Missing localized Settings switch '$key' [$tag]"
                        }
                    }
                    foreach ($fieldName in 'ApachePort','MariaDbPort') {
                        $edit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, $fieldName)
                        $confirm = Find-PortConfirm $hwnd $edit $dpi
                        if ([RealLauncherWindow]::IsWindowEnabled($confirm)) { throw "Confirm enabled for unchanged port '$fieldName' [$tag]" }
                    }
                    $settingsFile = Join-Path $OutputDirectory "settings-$tag.png"
                    Save-WindowPng $hwnd $settingsFile -TestDpi $dpi -IsDark $isDark
                    if ($dpi -in $aboutDpis) {
                        $comboText = if ($lang -eq 'cs') { 'Podle syst' + [char]0x00E9 + 'mu' } else { 'System' }
                        $comboFile = Join-Path $OutputDirectory "dropdown-$tag.png"
                        Save-OpenComboPng $hwnd $comboFile $isDark $comboText $dpi
                    }
                    if ($dpi -in $langDropdownDpis) {
                        $langComboText = if ($lang -eq 'cs') { [char]0x010C + 'e' + [char]0x0161 + 'tina' } else { 'English' }
                        $langComboFile = Join-Path $OutputDirectory "dropdown-lang-$tag.png"
                        Save-OpenComboPng $hwnd $langComboFile $isDark $langComboText $dpi
                    }

                    if ($dpi -in $aboutDpis) {
                        if ($checkDrag) {
                            $point = Get-ControlCenter ([RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'ApachePort'))
                            Invoke-WindowDragProbe $hwnd 'Apache port input' $point.X $point.Y $false
                            $dbEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'MariaDbPort')
                            $disabledConfirm = Find-PortConfirm $hwnd $dbEdit $dpi
                            if ([RealLauncherWindow]::IsWindowEnabled($disabledConfirm)) { throw 'Expected a disabled port confirm button' }
                            $point = Get-ControlCenter $disabledConfirm
                            Invoke-WindowDragProbe $hwnd 'disabled MariaDB port confirmation' $point.X $point.Y $false
                            $point = Get-ControlCenter ([RealLauncherWindow]::FindVisibleButton($hwnd, $aboutNav, $true))
                            Invoke-WindowDragProbe $hwnd 'About navigation button' $point.X $point.Y $false
                            [RealLauncherWindow]::LeftDrag($point.X, $point.Y, 0, 0) # Real click still opens About.
                        } else { Invoke-Button $hwnd $aboutNav }
                        Wait-Until "About page [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, 'GitHub', $true) -ne [IntPtr]::Zero }
                        if ($checkDrag) {
                            $start = New-Object RealLauncherWindow+NativePoint
                            $start.X = 200; $start.Y = 34 # Painted About identity card, not the GitHub button.
                            if (![RealLauncherWindow]::ClientToScreen($hwnd, [ref] $start)) { throw 'Missing About client origin' }
                            Invoke-WindowDragProbe $hwnd 'About identity card' $start.X $start.Y $true
                        }
                        $aboutFile = Join-Path $OutputDirectory "about-$tag.png"
                        Save-WindowPng $hwnd $aboutFile -TestDpi $dpi -IsDark $isDark -CheckAboutLogo
                        $phpSwitch = Get-UiLabel $lang 'ShowPhpErrors'
                        Invoke-Button $hwnd (Get-UiLabel $lang 'PhpVersions')
                        Wait-Until "PHP page [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, $phpSwitch, $true) -ne [IntPtr]::Zero }
                        Save-WindowPng $hwnd (Join-Path $OutputDirectory "php-$tag.png") -TestDpi $dpi -IsDark $isDark
                    }

                    $overflows = @(Select-String -LiteralPath $matrixLog -SimpleMatch 'Text overflow:' | ForEach-Object { $_.Line })
                    if ($overflows.Count -gt 0) {
                        throw "Text overflow logged in real window [$tag]: $($overflows -join ' | ')"
                    }

                    if (!$signal.Set() -or !$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0) {
                        throw "Matrix launcher [$tag] did not exit gracefully"
                    }
                } catch {
                    $matrixCrash = Join-Path $matrixFolder 'app/logs/crash.log'
                    if (Test-Path -LiteralPath $matrixCrash) { Write-Host '--- app/logs/crash.log ---'; Get-Content -LiteralPath $matrixCrash | Write-Host }
                    if (Test-Path -LiteralPath $matrixLog) { Get-Content -LiteralPath $matrixLog | Write-Host }
                    $failures.Add("matrix[$tag]: $_")
                    Write-Host "Real-window matrix failure [$tag]: $_"
                } finally {
                    if ($proc) {
                        if (!$proc.HasExited) { $proc.Kill(); [void] $proc.WaitForExit(15000) }
                        $proc.Dispose()
                    }
                    $signal.Dispose()
                }
            }
        }
    }

    # Part B: real auto-apply flow (toggle, theme, language, DB port + Apache reload, root, Apache port) + live System theme switch.
    $env:SIMPLEWAMP_TEST_DPI = $null
    $registry.SetValue($preferenceName, 1, [Microsoft.Win32.RegistryValueKind]::DWord)
    $applyDest = Join-Path $WorkDirectory 'real-auto-apply'
    Expand-Archive -LiteralPath $PackageZip -DestinationPath $applyDest
    $folder = Join-Path $applyDest ([IO.Path]::GetFileNameWithoutExtension($PackageZip))
    $ports = @(Get-FreePorts 4)
    $apachePort1 = $ports[0]; $dbPort1 = $ports[1]; $apachePort2 = $ports[2]; $dbPort2 = $ports[3]
    $ini = Join-Path $folder 'app/settings/simplewamp.ini'
    if (Test-Path -LiteralPath $ini) { throw 'Expected a fresh package with no simplewamp.ini' }
    Write-LauncherIni -Path $ini -ApachePort $apachePort1 -MariaDbPort $dbPort1 `
        -RootDirectory '{path}/root' -Language 'en' -Theme 'system'
    $dbProbeCode = @'
<?php
header('Content-Type: application/json');
$out = ['default_port' => (string)ini_get('mysqli.default_port'), 'version' => null, 'error' => null];
try {
    mysqli_report(MYSQLI_REPORT_ERROR | MYSQLI_REPORT_STRICT);
    $db = mysqli_connect('127.0.0.1', 'root', 'simplew');
    $out['version'] = $db->query('SELECT VERSION()')->fetch_row()[0];
    $db->close();
} catch (Throwable $e) { $out['error'] = $e->getMessage(); }
echo json_encode($out);
'@
    [IO.File]::WriteAllText((Join-Path $folder 'root/probe-db-default.php'), $dbProbeCode)
    $altRoot = Join-Path $folder 'altroot'
    [void](New-Item -ItemType Directory -Force -Path $altRoot)
    [IO.File]::WriteAllText((Join-Path $altRoot 'probe-root.txt'), 'ALT-ROOT-OK')
    [IO.File]::WriteAllText((Join-Path $altRoot 'probe-db-default.php'), $dbProbeCode)

    $exitId = [Guid]::NewGuid().ToString('N')
    $signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
    $proc = $null
    $log = Join-Path $folder 'app/logs/simplewamp.log'
    try {
        $proc = Start-Process -FilePath (Join-Path $folder 'SimpleWAMP.exe') -WorkingDirectory $folder `
            -ArgumentList @('--ci-exit-event', $exitId) -PassThru
        Wait-Until 'the auto-apply launcher and both servers to start' {
            $proc.Refresh()
            if ($proc.HasExited) { throw "Auto-apply launcher exited prematurely (exit $($proc.ExitCode))" }
            $proc.MainWindowHandle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $log) -and
                (Select-String -LiteralPath $log -SimpleMatch "Apache: ready on 127.0.0.1:$apachePort1" -Quiet) -and
                (Select-String -LiteralPath $log -SimpleMatch "MariaDB: ready on 127.0.0.1:$dbPort1" -Quiet)
        } 60
        $hwnd = $proc.MainWindowHandle
        if (!(Test-TitleTheme $hwnd $false)) { throw 'System theme at auto-apply start is not light' }
        $before = @(Get-ServerStartLines $log)
        if ($before.Count -ne 2) { throw 'Expected exactly two original server starts' }

        Invoke-Button $hwnd 'Settings'
        $toggleCrops = Get-SettingsControlCrops $hwnd
        $beforeToggle = Join-Path $OutputDirectory $cropsPngs.BeforeToggle
        $afterToggle = Join-Path $OutputDirectory $cropsPngs.AfterToggle
        Save-WindowPng $hwnd $beforeToggle
        $toggle = [RealLauncherWindow]::FindVisibleButton($hwnd, 'Close to the system tray', $true)
        if ($toggle -eq [IntPtr]::Zero -or ![RealLauncherWindow]::ClickButton($toggle)) { throw 'Close to tray toggle failed' }
        Save-WindowPng $hwnd $afterToggle
        Assert-SettingsCropsUnchanged $toggleCrops $beforeToggle $afterToggle
        Wait-Until 'auto-apply to persist close_to_tray=0' {
            Test-IniPatternShared $ini '^close_to_tray=0$'
        }
        # Test both live setting values with the same SC_MINIMIZE used by the title bar.
        if (!(Test-IniPatternShared $ini '^minimize_to_tray=0$')) { throw 'Minimize to tray must default to off' }
        $draftEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'ApachePort')
        if (![RealLauncherWindow]::FocusEditByClick($draftEdit)) { throw 'Could not focus Apache port for deactivation probe' }
        Set-SettingFieldText $hwnd 'ApachePort' ([string] $apachePort2)
        if (![RealLauncherWindow]::SendSystemCommand($hwnd, 0xF020)) { throw 'Could not minimize to taskbar' }
        Wait-Until 'minimize OFF: visible iconic taskbar window' { Test-LauncherMinimizeState $hwnd 'taskbar' } 5
        if (![RealLauncherWindow]::SendSystemCommand($hwnd, 0xF120)) { throw 'Could not restore taskbar window' }
        Wait-Until 'taskbar restore' { Test-LauncherMinimizeState $hwnd 'restored' } 5
        if ([RealLauncherWindow]::ReadEditText($draftEdit) -ne [string] $apachePort2 -or
            !(Test-IniPatternShared $ini "^apache_port=$apachePort1$")) {
            throw 'Taskbar deactivation discarded or committed the Apache draft'
        }
        $minimizeLabel = Get-UiLabel 'en' 'MinimizeToTray'
        Invoke-Button $hwnd $minimizeLabel
        Wait-Until 'minimize_to_tray=1 persisted' { Test-IniPatternShared $ini '^minimize_to_tray=1$' } 5
        if (![RealLauncherWindow]::FocusEditByClick($draftEdit)) { throw 'Could not focus Apache port before hiding to tray' }
        Set-SettingFieldText $hwnd 'ApachePort' ([string] $apachePort2)
        if (![RealLauncherWindow]::SendSystemCommand($hwnd, 0xF020)) { throw 'Could not minimize to tray' }
        Wait-Until 'minimize ON: hidden non-iconic window' { Test-LauncherMinimizeState $hwnd 'tray' } 5
        if (![RealLauncherWindow]::RestoreViaNotifyIcon($hwnd)) { throw 'NotifyIcon callback did not restore the window' }
        Wait-Until 'tray restore of the same HWND' { Test-LauncherMinimizeState $hwnd 'restored' } 5
        if ([RealLauncherWindow]::ReadEditText($draftEdit) -ne [string] $apachePort1 -or
            !(Test-IniPatternShared $ini "^apache_port=$apachePort1$")) {
            throw 'Hiding to tray did not discard the unconfirmed Apache draft'
        }
        Invoke-Button $hwnd $minimizeLabel
        Wait-Until 'minimize_to_tray returned to 0' { Test-IniPatternShared $ini '^minimize_to_tray=0$' } 5
        Write-Host 'PASS: minimize OFF uses taskbar; ON hides to tray and NotifyIcon restores the same window'
        Set-SettingCombo $hwnd 'System' 2
        Wait-Until 'theme=dark persisted and DWM updated' {
            (Test-IniPatternShared $ini '^theme=dark$') -and (Test-TitleTheme $hwnd $true)
        }
        Set-SettingCombo $hwnd 'Dark' 0
        Wait-Until 'theme=system persisted and DWM restored' {
            (Test-IniPatternShared $ini '^theme=system$') -and (Test-TitleTheme $hwnd $false)
        }
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        Assert-PortConfirmNames $hwnd 'Confirm port' 100
        Set-SettingCombo $hwnd 'English' 1
        Wait-Until 'language=cs persisted and Czech nav visible' {
            (Test-IniPatternShared $ini '^language=cs$') -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, ('P' + [string][char]0x0159 + 'ehled'), $true) -ne [IntPtr]::Zero)
        }
        Assert-PortConfirmNames $hwnd 'Potvrdit port' 100
        Set-SettingCombo $hwnd ([string][char]0x010C + 'e' + [string][char]0x0161 + 'tina') 0
        Wait-Until 'language=en restored and English nav visible' {
            (Test-IniPatternShared $ini '^language=en$') -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Overview', $true) -ne [IntPtr]::Zero)
        }
        Assert-PortConfirmNames $hwnd 'Confirm port' 100
        $afterLook = @(Get-ServerStartLines $log)
        if (($before -join "`n") -cne ($afterLook -join "`n")) { throw 'UI-only settings (toggle/theme/language) restarted or reloaded a server' }
        Write-Host 'PASS: toggle, theme and language auto-apply restarted zero servers'

        # MariaDB confirmation restarts MariaDB and gracefully reloads Apache.
        $apacheStartsBefore = @(Select-String -LiteralPath $log -Pattern ' Apache: started PID ').Count
        $dbStartsBefore = @(Select-String -LiteralPath $log -Pattern ' MariaDB: started PID ').Count
        $reloadsBefore = @(Select-String -LiteralPath $log -Pattern ' Apache: signaled ap\d+_restart').Count
        $dbEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'MariaDbPort')
        if (![RealLauncherWindow]::FocusEditByClick($dbEdit)) { throw 'Could not focus MariaDB port' }
        Set-SettingFieldText $hwnd 'MariaDbPort' ([string] $dbPort2)
        Invoke-PortConfirmClick $hwnd $dbEdit 100
        Wait-Until 'MariaDB port change applied and both services ready' {
            (Test-IniPatternShared $ini "^mariadb_port=$dbPort2$") -and
            (Select-String -LiteralPath $log -SimpleMatch "MariaDB: ready on 127.0.0.1:$dbPort2" -Quiet) -and
            (@(Select-String -LiteralPath $log -Pattern ' Apache: signaled ap\d+_restart').Count -ge ($reloadsBefore + 1)) -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Close to the system tray', $true) -ne [IntPtr]::Zero)
        } 60
        if (!(Test-MariaDbRestartAndApacheReload $apacheStartsBefore $dbStartsBefore $reloadsBefore `
            @(Select-String -LiteralPath $log -Pattern ' Apache: started PID ').Count `
            @(Select-String -LiteralPath $log -Pattern ' MariaDB: started PID ').Count `
            @(Select-String -LiteralPath $log -Pattern ' Apache: signaled ap\d+_restart').Count)) {
            throw 'Expected one MariaDB restart and one graceful Apache reload, without a cold Apache restart'
        }
        Wait-Until 'PHP connects to MariaDB on the new default port' {
            try {
                $json = (Get-HttpText "http://127.0.0.1:$apachePort1/probe-db-default.php") | ConvertFrom-Json
                return ($json.default_port -eq [string] $dbPort2) -and ($json.version -match 'MariaDB') -and (!$json.error)
            } catch { return $false }
        } 30
        Write-Host "PASS: MariaDB moved to $dbPort2 and Apache reloaded its PHP default port"

        # Invalid DocumentRoot (empty and package folder) must be rejected without writing INI or reloading Apache.
        $reloadsBeforeBadRoot = @(Select-String -LiteralPath $log -Pattern ' Apache: signaled ap\d+_restart').Count
        $iniBeforeBadRoot = Read-IniShared $ini
        Set-SettingField $hwnd 'DocumentRoot' ''
        Start-Sleep -Milliseconds 400
        Set-SettingField $hwnd 'DocumentRoot' '{path}'
        Start-Sleep -Milliseconds 400
        if ((Read-IniShared $ini) -cne $iniBeforeBadRoot) {
            throw 'Invalid DocumentRoot unexpectedly modified simplewamp.ini'
        }
        if (@(Select-String -LiteralPath $log -Pattern ' Apache: signaled ap\d+_restart').Count -ne $reloadsBeforeBadRoot) {
            throw 'Invalid DocumentRoot unexpectedly reloaded Apache'
        }
        Write-Host 'PASS: Empty and package-folder DocumentRoot rejected without INI write or Apache reload'

        # DocumentRoot change gracefully reloads Apache and leaves MariaDB untouched.
        $dbStartsBeforeRoot = @(Select-String -LiteralPath $log -Pattern ' MariaDB: started PID ').Count
        $reloadsBeforeRoot = @(Select-String -LiteralPath $log -Pattern ' Apache: signaled ap\d+_restart').Count
        Set-SettingField $hwnd 'DocumentRoot' '{path}/altroot'
        Wait-Until 'DocumentRoot change persisted and Apache reloaded' {
            (Test-IniPatternShared $ini '^root_directory=\{path\}/altroot$') -and
            (@(Select-String -LiteralPath $log -Pattern ' Apache: signaled ap\d+_restart').Count -eq ($reloadsBeforeRoot + 1)) -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Close to the system tray', $true) -ne [IntPtr]::Zero)
        } 60
        if (@(Select-String -LiteralPath $log -Pattern ' MariaDB: started PID ').Count -ne $dbStartsBeforeRoot) {
            throw 'DocumentRoot change unexpectedly restarted MariaDB'
        }
        Wait-Until 'Apache to serve content from the new DocumentRoot' {
            try { return (Get-HttpText "http://127.0.0.1:$apachePort1/probe-root.txt").Trim() -eq 'ALT-ROOT-OK' }
            catch { return $false }
        } 30
        Write-Host 'PASS: DocumentRoot auto-apply reloaded Apache and served altroot without restarting MariaDB'

        # Apache port change restarts Apache on new port and leaves MariaDB untouched.
        $restartCrops = Get-SettingsControlCrops $hwnd
        $beforeRestart = Join-Path $OutputDirectory $cropsPngs.BeforeApacheRestart
        $duringRestart = Join-Path $OutputDirectory $cropsPngs.ApacheRestart
        Save-WindowPng $hwnd $beforeRestart
        Set-SettingField $hwnd 'ApachePort' ([string] $apachePort2)
        Wait-Until 'Apache-only restart notice' {
            Select-String -LiteralPath $log -SimpleMatch 'Settings restarting: Restarting Apache' -Quiet
        } 10 5
        Save-WindowPng $hwnd $duringRestart -MessageTone 'muted'
        Assert-SettingsCropsUnchanged $restartCrops $beforeRestart $duringRestart
        Wait-Until 'Apache port change applied and serving on new port' {
            (Test-IniPatternShared $ini "^apache_port=$apachePort2$") -and
            (Select-String -LiteralPath $log -SimpleMatch "Apache: ready on 127.0.0.1:$apachePort2" -Quiet) -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Close to the system tray', $true) -ne [IntPtr]::Zero)
        } 60
        if (@(Select-String -LiteralPath $log -Pattern ' MariaDB: started PID ').Count -ne $dbStartsBeforeRoot) {
            throw 'Apache port change unexpectedly restarted MariaDB'
        }
        if ((Get-HttpText "http://127.0.0.1:$apachePort2/probe-root.txt").Trim() -ne 'ALT-ROOT-OK') {
            throw 'Apache did not serve altroot on its new port'
        }
        Write-Host "PASS: Apache moved to $apachePort2 without restarting MariaDB"

        Invoke-Button $hwnd 'Overview'
        Wait-Until 'the Overview page to be visible' { [RealLauncherWindow]::FindVisibleButton($hwnd, 'Open localhost', $false) -ne [IntPtr]::Zero }
        $afterFile = Join-Path $OutputDirectory $afterApplyPng
        Save-WindowPng $hwnd $afterFile -TestDpi 100 -IsDark $false -CheckOverviewCards

        # The MariaDB restart button performs graceful stop+start without restarting Apache.
        $logLinesBeforeDbRestart = @(Get-Content -LiteralPath $log)
        $dbStartsBeforeBtn = @($logLinesBeforeDbRestart | Where-Object { $_ -match ' MariaDB: started PID ' }).Count
        $dbReadyBeforeBtn = @($logLinesBeforeDbRestart | Where-Object { $_ -like "*MariaDB: ready on 127.0.0.1:$dbPort2*" }).Count
        Wait-Until 'both restart buttons enabled on Overview' {
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Restart Apache', $true) -ne [IntPtr]::Zero) -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Restart MariaDB', $true) -ne [IntPtr]::Zero)
        } 15
        $dbRestartsBeforeBtn = @($logLinesBeforeDbRestart | Where-Object { $_ -match ' MariaDB: restarting\s*$' }).Count
        Invoke-Button $hwnd 'Restart MariaDB'
        Wait-Until 'MariaDB restart button to begin restarting' {
            @(Select-String -LiteralPath $log -Pattern ' MariaDB: restarting\s*$').Count -ge ($dbRestartsBeforeBtn + 1)
        } 15 25
        # Overview restart must not paint any transient message in the bottom-right strip (during or after restart).
        Save-WindowPng $hwnd (Join-Path $WorkDirectory 'overview-restart-during.png') -TestDpi 100 -IsDark $false -MessageTone 'clear'
        Wait-Until 'MariaDB restart button to finish graceful stop+start and return to Running' {
            (@(Select-String -LiteralPath $log -Pattern ' MariaDB: started PID ').Count -ge ($dbStartsBeforeBtn + 1)) -and
            (@(Select-String -LiteralPath $log -SimpleMatch "MariaDB: ready on 127.0.0.1:$dbPort2").Count -ge ($dbReadyBeforeBtn + 1)) -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Restart Apache', $true) -ne [IntPtr]::Zero) -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Restart MariaDB', $true) -ne [IntPtr]::Zero) -and
            ([RealLauncherWindow]::FindVisibleButton($hwnd, 'Stop', $true) -ne [IntPtr]::Zero)
        } 60
        Save-WindowPng $hwnd (Join-Path $WorkDirectory 'overview-restart-after.png') -TestDpi 100 -IsDark $false -MessageTone 'clear'
        $restartInfo = Assert-MariaDbRestartLog $logLinesBeforeDbRestart @(Get-Content -LiteralPath $log) $dbPort2
        if ((Get-HttpText "http://127.0.0.1:$apachePort2/probe-root.txt").Trim() -ne 'ALT-ROOT-OK') {
            throw 'Apache stopped serving altroot after Restart MariaDB button'
        }
        $probeAfterDbRestart = Get-HttpText "http://127.0.0.1:$apachePort2/probe-db-default.php" | ConvertFrom-Json
        if ($probeAfterDbRestart.error -or ($probeAfterDbRestart.default_port -ne [string] $dbPort2) -or ($probeAfterDbRestart.version -notmatch 'MariaDB')) {
            throw "MariaDB did not answer mysqli after Restart MariaDB button: default_port=$($probeAfterDbRestart.default_port), version=$($probeAfterDbRestart.version), error=$($probeAfterDbRestart.error)"
        }
        Write-Host "PASS: Restart MariaDB button restarted MariaDB cleanly (PID $($restartInfo.OldMariaDbPid) -> $($restartInfo.NewMariaDbPid)) without touching Apache (PID $($restartInfo.ApachePid))"

        # Runtime System theme change via ImmersiveColorSet.
        $registry.SetValue($preferenceName, 0, [Microsoft.Win32.RegistryValueKind]::DWord)
        $settingResult = [IntPtr]::Zero
        [void] [RealLauncherWindow]::SendMessageTimeout([IntPtr] 0xffff, 0x001A, [IntPtr]::Zero,
            'ImmersiveColorSet', 2, 1000, [ref] $settingResult)
        Wait-Until 'a running System-theme launcher to apply dark mode' {
            (Test-TitleTheme $hwnd $true) -and (Select-String -LiteralPath $log -SimpleMatch 'Theme applied: dark' -Quiet)
        }
        Write-Host 'PASS: active System theme followed AppsUseLightTheme and ImmersiveColorSet'

        $applyOverflows = @(Select-String -LiteralPath $log -SimpleMatch 'Text overflow:' | ForEach-Object { $_.Line })
        if ($applyOverflows.Count -gt 0) {
            throw "Text overflow logged in auto-apply window: $($applyOverflows -join ' | ')"
        }

        if (!$signal.Set() -or !$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0) {
            throw 'Auto-apply launcher did not exit gracefully'
        }
    } catch {
        $applyCrash = Join-Path $folder 'app/logs/crash.log'
        if (Test-Path -LiteralPath $applyCrash) { Write-Host '--- app/logs/crash.log ---'; Get-Content -LiteralPath $applyCrash | Write-Host }
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log | Write-Host }
        $failures.Add("auto-apply: $_")
        Write-Host "Real-window auto-apply failure: $_"
    } finally {
        if ($proc) {
            if (!$proc.HasExited) { $proc.Kill(); [void] $proc.WaitForExit(15000) }
            $proc.Dispose()
        }
        $signal.Dispose()
    }

    # Part C: Real-window evidence for interactive/error states across light/dark x en/cs x 100%/150%:
    # notice bar (Overview + Settings), Applied status, port-conflict card + hover, Change-port focus, invalid port, apply-error status, Restarting status.
    $statesDest = Join-Path $WorkDirectory 'real-states'
    Expand-Archive -LiteralPath $PackageZip -DestinationPath $statesDest
    $statesFolder = Join-Path $statesDest ([IO.Path]::GetFileNameWithoutExtension($PackageZip))
    $stateIni = Join-Path $statesFolder 'app/settings/simplewamp.ini'
    $stateLog = Join-Path $statesFolder 'app/logs/simplewamp.log'

    foreach ($theme in $themes) {
        $isDark = $theme -eq 'dark'
        $registry.SetValue($preferenceName, [int] (!$isDark), [Microsoft.Win32.RegistryValueKind]::DWord)
        foreach ($lang in $languages) {
            $overviewNav = Get-UiLabel $lang 'Overview'
            $settingsNav = Get-UiLabel $lang 'Settings'
            $closeSwitch = Get-UiLabel $lang 'CloseToTray'
            $changePortBtn = Get-UiLabel $lang 'ChangePort'
            $dismissBtn = Get-UiLabel $lang 'Dismiss'
            $startBtn = Get-UiLabel $lang 'Start'
            $stopBtn = Get-UiLabel $lang 'Stop'
            $restartApacheBtn = Get-UiLabel $lang 'RestartApache'
            foreach ($dpi in $stateDpis) {
                $tag = "$theme-$dpi-$lang"
                $exitId = [Guid]::NewGuid().ToString('N')
                $signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
                $proc = $null
                $script:stateListener1 = $null
                $script:stateListener2 = $null
                try {
                    if (Test-Path -LiteralPath $stateLog) { Remove-Item -LiteralPath $stateLog -Force }
                    $statePorts = @(Get-FreePorts 5)
                    $ap1 = $statePorts[0]; $db1 = $statePorts[1]; $busyAp = $statePorts[2]; $db2 = $statePorts[3]; $liveAp = $statePorts[4]
                    # Invalid root_directory={path} triggers real startup NoticeBar + fallback to {path}/root (no backdoor).
                    Write-LauncherIni -Path $stateIni -ApachePort $ap1 -MariaDbPort $db1 -RootDirectory '{path}' -Language $lang -Theme $theme -AutoStart 1
                    $script:stateListener1 = Start-PortBlocker $ap1
                    if ($dpi -eq $dualConflictDpi) { $script:stateListener2 = Start-PortBlocker $db1 }

                    $env:SIMPLEWAMP_TEST_DPI = [string] $dpi
                    $proc = Start-Process -FilePath (Join-Path $statesFolder 'SimpleWAMP.exe') -WorkingDirectory $statesFolder `
                        -ArgumentList @('--ci-exit-event', $exitId) -PassThru
                    if ($dpi -eq $dualConflictDpi) {
                        Wait-Until "both startup ports blocked [$tag]" {
                            $proc.Refresh()
                            if ($proc.HasExited) { throw "Error-rail launcher exited prematurely [$tag]" }
                            $proc.MainWindowHandle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $stateLog) -and
                                (Select-String -LiteralPath $stateLog -SimpleMatch "Port $ap1" -Quiet) -and
                                (Select-String -LiteralPath $stateLog -SimpleMatch "Port $db1" -Quiet) -and
                                ([RealLauncherWindow]::FindVisibleButton($proc.MainWindowHandle, $changePortBtn, $true) -ne [IntPtr]::Zero) -and
                                ([RealLauncherWindow]::FindVisibleButton($proc.MainWindowHandle, $dismissBtn, $true) -ne [IntPtr]::Zero)
                        } -Seconds 60 -LogPath $stateLog -WatchPorts @($ap1, $db1) -DiagTag "$tag-error-rail" -DiagOutputDir $OutputDirectory
                        if (@(Get-ServerStartLines $stateLog).Count -ne 0) { throw "A server started despite both blockers [$tag]" }
                        $fErrorRail = Join-Path $OutputDirectory "state-error-rail-$tag.png"
                        Save-WindowPng $proc.MainWindowHandle $fErrorRail -TestDpi $dpi -IsDark $isDark -ExtraLogicalHeight 28 -CheckErrorRail -MessageTone 'red'
                        if ($lang -eq $clearedOverviewLanguage) {
                            $conflictHwnd = $proc.MainWindowHandle
                            Stop-PortBlocker $script:stateListener1; $script:stateListener1 = $null
                            Stop-PortBlocker $script:stateListener2; $script:stateListener2 = $null
                            Wait-Until "both conflict cards cleared on the same Overview [$tag]" {
                                $proc.Refresh()
                                if ($proc.HasExited -or $proc.MainWindowHandle -ne $conflictHwnd) { throw "Overview window changed [$tag]" }
                                ([RealLauncherWindow]::FindVisibleButton($conflictHwnd, $changePortBtn, $false) -eq [IntPtr]::Zero) -and
                                    ([RealLauncherWindow]::FindVisibleButton($conflictHwnd, $startBtn, $true, 1) -ne [IntPtr]::Zero)
                            } -Seconds 15 -LogPath $stateLog -DiagTag "$tag-conflict-cleared" -DiagOutputDir $OutputDirectory
                            Start-Sleep -Milliseconds 150 # Let queued paint finish; do not request a repaint.
                            $clearedPng = Join-Path $OutputDirectory "overview-after-conflict-cleared-$theme-$dpi.png"
                            Save-ClearedOverviewPng $conflictHwnd $startBtn (Get-UiLabel $lang 'OpenLocalhost') $clearedPng $dpi $isDark

                            # Restore both blockers so the existing one-port recovery scenario is unchanged.
                            $script:stateListener1 = Start-PortBlocker $ap1
                            $script:stateListener2 = Start-PortBlocker $db1
                            Wait-Until "both conflict cards restored [$tag]" {
                                [RealLauncherWindow]::FindVisibleButton($conflictHwnd, $changePortBtn, $true, 1) -ne [IntPtr]::Zero
                            } -Seconds 15 -LogPath $stateLog -DiagTag "$tag-conflict-restored" -DiagOutputDir $OutputDirectory
                        }
                        Stop-PortBlocker $script:stateListener2; $script:stateListener2 = $null
                        Invoke-Button $proc.MainWindowHandle $startBtn # Only MariaDB's port is free.
                    }
                    Wait-Until "state-capture launcher [$tag] notice + Apache port conflict + MariaDB ready" {
                        $proc.Refresh()
                        if ($proc.HasExited) { throw "State launcher exited prematurely [$tag] (exit $($proc.ExitCode))" }
                        $proc.MainWindowHandle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $stateLog) -and
                            (Select-String -LiteralPath $stateLog -SimpleMatch "MariaDB: ready on 127.0.0.1:$db1" -Quiet) -and
                            (Select-String -LiteralPath $stateLog -SimpleMatch "Port $ap1" -Quiet) -and
                            ([RealLauncherWindow]::FindVisibleButton($proc.MainWindowHandle, $changePortBtn, $true) -ne [IntPtr]::Zero) -and
                            ([RealLauncherWindow]::FindVisibleButton($proc.MainWindowHandle, $dismissBtn, $true) -ne [IntPtr]::Zero)
                    } -Seconds 60 -LogPath $stateLog -WatchPorts @($ap1, $db1, 8080, 3307) -DiagTag $tag -DiagOutputDir $OutputDirectory
                    $hwnd = $proc.MainWindowHandle
                    if (!(Test-TitleTheme $hwnd $isDark)) { throw "DWM title bar theme [$tag] is not $theme" }

                    # 1. Overview with NoticeBar + Apache conflict card + Settings amber badge (window expanded by 28 logical px).
                    # At 100% DPI MariaDB just started from a blocked state whose conflict filled the bottom-right strip in state-error-rail;
                    # the strip must now be cleared instead of showing the stale MariaDB port-conflict error.
                    $fNotice = Join-Path $OutputDirectory "state-notice-$tag.png"
                    if ($dpi -eq 100) {
                        Save-WindowPng $hwnd $fNotice -TestDpi $dpi -IsDark $isDark -ExtraLogicalHeight 28 -MessageTone 'clear'
                    } else {
                        Save-WindowPng $hwnd $fNotice -TestDpi $dpi -IsDark $isDark -ExtraLogicalHeight 28
                    }

                    # 2. Switch to Settings via ChangePort while NoticeBar is still visible, trigger green Applied status.
                    Invoke-Button $hwnd $changePortBtn
                    Wait-Until "Settings visible with NoticeBar [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero }
                    Invoke-Button $hwnd $closeSwitch
                    Wait-Until "Applied logged with NoticeBar [$tag]" {
                        (Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied' -Quiet) -and
                        ([RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero)
                    }
                    Start-Sleep -Milliseconds 120
                    $fNoticeSettings = Join-Path $OutputDirectory "state-notice-settings-$tag.png"
                    Save-WindowPng $hwnd $fNoticeSettings -TestDpi $dpi -IsDark $isDark -ExtraLogicalHeight 28

                    # 3. Dismiss NoticeBar and capture Settings with green Applied/Pouzito status line.
                    Invoke-Button $hwnd $dismissBtn
                    Wait-Until "NoticeBar dismissed [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, $dismissBtn, $false) -eq [IntPtr]::Zero }
                    Start-Sleep -Milliseconds 120
                    $fApplied = Join-Path $OutputDirectory "state-status-applied-$tag.png"
                    Save-WindowPng $hwnd $fApplied -TestDpi $dpi -IsDark $isDark

                    # 4. Clean Overview with amber port-conflict card + amber dot + hovered ChangePort button.
                    Invoke-Button $hwnd $overviewNav
                    Wait-Until "Overview conflict card [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, $changePortBtn, $true) -ne [IntPtr]::Zero }
                    Invoke-HoverButton $hwnd $changePortBtn
                    Start-Sleep -Milliseconds 100
                    $fConflict = Join-Path $OutputDirectory "state-conflict-$tag.png"
                    Save-WindowPng $hwnd $fConflict -TestDpi $dpi -IsDark $isDark

                    # 5. Click ChangePort -> Settings opens with ApachePort focused & selected.
                    Invoke-Button $hwnd $changePortBtn
                    Wait-Until "Settings focused ApachePort [$tag]" { [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'ApachePort') -ne [IntPtr]::Zero }
                    Start-Sleep -Milliseconds 120
                    $fFocus = Join-Path $OutputDirectory "state-focus-$tag.png"
                    Save-WindowPng $hwnd $fFocus -TestDpi $dpi -IsDark $isDark

                    # 6. Type invalid port 70000 without Enter -> red border + red status error.
                    Set-SettingFieldText $hwnd 'ApachePort' '70000'
                    $invalidEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'ApachePort')
                    if ([RealLauncherWindow]::IsWindowEnabled((Find-PortConfirm $hwnd $invalidEdit $dpi))) { throw 'Confirm enabled for an invalid port' }
                    Start-Sleep -Milliseconds 150
                    $fInvalid = Join-Path $OutputDirectory "state-invalid-port-$tag.png"
                    Save-WindowPng $hwnd $fInvalid -TestDpi $dpi -IsDark $isDark -MessageTone 'red-exact' -RejectedEdit $invalidEdit

                    $checkRevertSequence = $lang -eq $livePortLanguage -and $dpi -eq $livePortDpi
                    if ($checkRevertSequence) {
                        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
                        $expectedOwner = [Diagnostics.Process]::GetCurrentProcess().MainModule.ModuleName
                        $conflictTemplate = Get-ShortPortConflictTemplate $statesFolder $lang
                        $revertEntry = Get-Content -LiteralPath (Join-Path $statesFolder "app/settings/lang/$lang.ini") -Encoding UTF8 |
                            Where-Object { $_.StartsWith('InvalidValueRestored=') }
                        if (@($revertEntry).Count -ne 1) { throw 'Expected one packaged revert confirmation template' }
                        $expectedReverted = [string]::Format([Globalization.CultureInfo]::InvariantCulture,
                            $revertEntry.Substring('InvalidValueRestored='.Length), $ap1)
                        # Warm the provider on the same HWND while the validation message has no expiry.
                        $warmReading = Get-StatusStripReading $hwnd $dpi
                        if ($null -ne $warmReading.Error) {
                            Write-StatusStripDiagnostic $OutputDirectory "$tag-revert-setup" $warmReading $expectedReverted $warmReading.Error
                            throw "Could not warm status strip UI Automation: $($warmReading.Error)"
                        }
                    }

                    # Real Tab moves focus out of the invalid port; it must restore the saved text without a save.
                    $portEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'ApachePort')
                    $sinceTab = [Diagnostics.Stopwatch]::StartNew()
                    if (![RealLauncherWindow]::TabFromEdit($portEdit)) { throw "Could not Tab out of invalid port [$tag]" }
                    Wait-Until "saved Apache port restored after blur [$tag]" {
                        [RealLauncherWindow]::ReadEditText($portEdit) -eq [string] $ap1
                    } 2
                    if ($checkRevertSequence) {
                        $reading = $null
                        try {
                            $reading = Get-StatusStripReading $hwnd $dpi
                            $readMs = $sinceTab.ElapsedMilliseconds
                            Write-Host "Exact revert confirmation read ${readMs}ms after Tab [$tag]"
                            if ($null -ne $reading.Error -or !(Test-StatusStripName $reading.Name $expectedReverted)) {
                                throw "Expected exact revert confirmation '$expectedReverted' before conflict; read '$($reading.Name)'"
                            }
                        } catch {
                            Write-StatusStripDiagnostic $OutputDirectory "$tag-revert-confirmation" $reading $expectedReverted `
                                "$($_.Exception.Message) (elapsed since Tab: $($sinceTab.ElapsedMilliseconds)ms)"
                            throw
                        }
                    }
                    $fReverted = Join-Path $OutputDirectory "state-reverted-port-$tag.png"
                    Save-WindowPng $hwnd $fReverted -TestDpi $dpi -IsDark $isDark -MessageTone 'amber'
                    if ($checkRevertSequence) {
                        # The revert message expires, but the saved port is still blocked.
                        Wait-PortFeedback $hwnd 'ApachePort' '' $true $isDark $dpi "$tag-restored-port" $stateLog $OutputDirectory
                        $fSavedConflict = Join-Path $OutputDirectory (Get-PortFeedbackStatusPng $tag $true)
                        Save-WindowPng $hwnd $fSavedConflict -TestDpi $dpi -IsDark $isDark -MessageTone 'clear' -BusyEdit $portEdit
                    }

                    # Navigation also restores invalid root text, and shows the warning on the destination page.
                    $rootEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'DocumentRoot')
                    $savedRoot = [RealLauncherWindow]::ReadEditText($rootEdit)
                    Set-SettingFieldText $hwnd 'DocumentRoot' ''
                    Invoke-Button $hwnd $overviewNav
                    if ([RealLauncherWindow]::ReadEditText($rootEdit) -ne $savedRoot) { throw "Saved root not restored on navigation [$tag]" }
                    $fRevertedRoot = Join-Path $OutputDirectory "state-reverted-root-$tag.png"
                    Save-WindowPng $hwnd $fRevertedRoot -TestDpi $dpi -IsDark $isDark -MessageTone 'amber'

                    # 7. Confirm a blocked port on running Apache: save, stop the old server, show the conflict card.
                    Stop-PortBlocker $script:stateListener1; $script:stateListener1 = $null
                    Invoke-Button $hwnd $startBtn
                    Wait-Until "Apache started on $ap1 [$tag]" {
                        Select-String -LiteralPath $stateLog -SimpleMatch "Apache: ready on 127.0.0.1:$ap1" -Quiet
                    } -Seconds 60 -LogPath $stateLog -WatchPorts @($ap1, $db1) -DiagTag "$tag-apache-start" -DiagOutputDir $OutputDirectory
                    Invoke-Button $hwnd $settingsNav
                    Wait-Until "Settings ready for occupied-port confirmation [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero }
                    $beforeConfirm = @(Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied').Count
                    $script:stateListener2 = Start-PortBlocker $busyAp
                    if (![RealLauncherWindow]::FocusEditByClick($portEdit)) { throw "Could not focus Apache port [$tag]" }
                    if ($checkRevertSequence) {
                        Set-SettingFieldText $hwnd 'ApachePort' ([string] $busyAp)
                        $confirmButton = Find-PortConfirm $hwnd $portEdit $dpi
                        if (![RealLauncherWindow]::IsWindowEnabled($confirmButton)) { throw 'Valid occupied draft cannot be confirmed' }
                        Assert-PortConfirmNames $hwnd 'Confirm port' $dpi
                        Save-WindowPng $hwnd (Join-Path $OutputDirectory (Get-PortConfirmPng $theme $dpi)) -TestDpi $dpi -IsDark $isDark
                        Invoke-PortConfirmClick $hwnd $portEdit $dpi
                    } else { Set-SettingField $hwnd 'ApachePort' ([string] $busyAp) }
                    Wait-Until "occupied port was applied and old Apache stopped [$tag]" {
                        (Test-IniPatternShared $stateIni "^apache_port=$busyAp$") -and
                            (@(Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied').Count -eq ($beforeConfirm + 1)) -and
                            (Test-ApacheStoppedSinceStart @(Select-String -LiteralPath $stateLog -SimpleMatch ' Apache:' | ForEach-Object { $_.Line }))
                    } -Seconds 60 -LogPath $stateLog -WatchPorts @($ap1, $busyAp, $db1) -DiagTag "$tag-busy-apply" -DiagOutputDir $OutputDirectory
                    Wait-Until "saved Apache field is amber after confirmation [$tag]" {
                        Test-LivePortBorder $hwnd 'ApachePort' $isDark
                    } 2 50
                    $fConfirmed = Join-Path $OutputDirectory "state-status-confirmed-port-$tag.png"
                    Save-WindowPng $hwnd $fConfirmed -TestDpi $dpi -IsDark $isDark -MessageTone 'green' -BusyEdit $portEdit
                    if ($checkRevertSequence) {
                        Wait-PortFeedback $hwnd 'ApachePort' '' $true $isDark $dpi "$tag-confirmation-expired" $stateLog $OutputDirectory
                    }
                    Invoke-Button $hwnd $overviewNav
                    Wait-Until "Overview shows conflict after saved Apache port [$tag]" {
                        ([RealLauncherWindow]::FindVisibleButton($hwnd, $changePortBtn, $true) -ne [IntPtr]::Zero) -and
                            ([RealLauncherWindow]::FindVisibleButton($hwnd, $restartApacheBtn, $false) -eq [IntPtr]::Zero)
                    }
                    if ($checkRevertSequence) {
                        Invoke-Button $hwnd $changePortBtn
                        Wait-PortFeedback $hwnd 'ApachePort' '' $true $isDark $dpi "$tag-confirmed-port-revisit" $stateLog $OutputDirectory
                    }
                    Stop-PortBlocker $script:stateListener2; $script:stateListener2 = $null

                    # 8. MariaDB-only restart notice; Apache remains stopped after the occupied change.
                    Invoke-Button $hwnd $settingsNav
                    Wait-Until "Settings ready for MariaDB-only apply [$tag]" {
                        [RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero
                    }
                    $appliedBeforeDb = @(Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied').Count
                    Set-SettingField $hwnd 'MariaDbPort' ([string] $db2)
                    Wait-Until "Settings restarting MariaDB [$tag]" {
                        Select-String -LiteralPath $stateLog -Pattern 'Settings restarting: (Restarting|Restartuji) MariaDB' -Quiet
                    } 15 25
                    $fRestarting = Join-Path $OutputDirectory "state-status-restarting-$tag.png"
                    Save-WindowPng $hwnd $fRestarting -TestDpi $dpi -IsDark $isDark
                    Wait-Until "MariaDB restarted on $db2 [$tag]" {
                        (Select-String -LiteralPath $stateLog -SimpleMatch "MariaDB: ready on 127.0.0.1:$db2" -Quiet) -and
                        ([RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero)
                    } -Seconds 60 -LogPath $stateLog -WatchPorts @($ap1, $db1, $db2) -DiagTag "$tag-db-restart" -DiagOutputDir $OutputDirectory

                    if ($lang -eq $livePortLanguage -and $dpi -eq $livePortDpi) {
                        Wait-Until "prior MariaDB apply completed [$tag]" {
                            @(Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied').Count -gt $appliedBeforeDb
                        } -Seconds 10 -LogPath $stateLog -DiagTag "$tag-live-port-setup" -DiagOutputDir $OutputDirectory
                        $liveEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'ApachePort')
                        $ownedDbEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'MariaDbPort')
                        if ($liveEdit -eq [IntPtr]::Zero -or $ownedDbEdit -eq [IntPtr]::Zero) { throw 'Settings port edits missing' }
                        if ([RealLauncherWindow]::ReadEditText($liveEdit) -ne [string] $busyAp) { throw 'Expected saved Apache port before live edit' }
                        $expectedBusy = Format-ExpectedPortConflict $conflictTemplate $liveAp $expectedOwner $PID
                        # Let the previous MariaDB apply confirmation run its full lifetime before testing a new draft.
                        Wait-Until "prior confirmation expired [$tag]" {
                            $baseline = Get-StatusStripReading $hwnd $dpi
                            $null -eq $baseline.Error -and (Test-StatusStripName $baseline.Name '')
                        } -Seconds 8 -LogPath $stateLog -DiagTag "$tag-live-port-baseline" -DiagOutputDir $OutputDirectory
                        $validEntry = Get-Content -LiteralPath (Join-Path $statesFolder "app/settings/lang/$lang.ini") -Encoding UTF8 |
                            Where-Object { $_.StartsWith('ValidChange=') }
                        if (@($validEntry).Count -ne 1) { throw 'Expected one packaged valid-change template' }
                        $validChange = $validEntry.Substring('ValidChange='.Length)
                        $beforeLive = @(Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied').Count
                        # Keep the draft in the same field, with no Enter, blur, or service restart.
                        if (![RealLauncherWindow]::FocusEditByClick($liveEdit)) { throw 'Apache port focus failed' }
                        $script:stateListener2 = Start-PortBlocker $liveAp
                        $sinceEdit = [Diagnostics.Stopwatch]::StartNew()
                        Set-SettingFieldText $hwnd 'ApachePort' ([string] $liveAp)
                        Wait-PortFeedback $hwnd 'ApachePort' $expectedBusy $true $isDark $dpi "$tag-live-port" $stateLog $OutputDirectory `
                            -ForbiddenText $validChange -SinceEdit $sinceEdit
                        if (Test-LivePortBorder $hwnd 'MariaDbPort' $isDark) { throw 'Own running MariaDB port appeared busy' }
                        Save-WindowPng $hwnd (Join-Path $OutputDirectory "settings-port-busy-$theme-$dpi.png") `
                            -TestDpi $dpi -IsDark $isDark -MessageTone 'amber' -BusyEdit $liveEdit

                        Stop-PortBlocker $script:stateListener2; $script:stateListener2 = $null
                        Wait-PortFeedback $hwnd 'ApachePort' '' $false $isDark $dpi "$tag-port-freed" $stateLog $OutputDirectory
                        $fCleared = Join-Path $OutputDirectory (Get-PortFeedbackStatusPng $tag $false)
                        Save-WindowPng $hwnd $fCleared -TestDpi $dpi -IsDark $isDark -MessageTone 'clear'
                        if ([RealLauncherWindow]::ReadEditText($liveEdit) -ne [string]$liveAp -or
                            @(Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied').Count -ne $beforeLive) {
                            throw 'Live probing unexpectedly committed or reverted an edited port'
                        }
                        if (![RealLauncherWindow]::FocusEditByClick($ownedDbEdit)) { throw 'Could not leave the unconfirmed Apache draft' }
                        Wait-Until "valid draft reverts without saving [$tag]" {
                            (Test-RevertedPort ([RealLauncherWindow]::EditHasFocus($liveEdit)) ([RealLauncherWindow]::ReadEditText($liveEdit)) $busyAp) -and
                                (Test-IniPatternShared $stateIni "^apache_port=$busyAp$") -and
                                (@(Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied').Count -eq $beforeLive)
                        } 3

                        # Apache is already stopped. Stop MariaDB, then establish a fresh saved-port conflict.
                        Invoke-Button $hwnd $overviewNav
                        Invoke-Button $hwnd $stopBtn
                        Wait-Until "MariaDB stopped before saved-port conflict [$tag]" {
                            [RealLauncherWindow]::FindVisibleButton($hwnd, $stopBtn, $false) -eq [IntPtr]::Zero -and
                                [RealLauncherWindow]::FindVisibleButton($hwnd, $startBtn, $true, 1) -ne [IntPtr]::Zero
                        } -Seconds 30 -LogPath $stateLog -DiagTag "$tag-db-for-live-port" -DiagOutputDir $OutputDirectory
                        $script:stateListener2 = Start-PortBlocker $db2
                        Invoke-Button $hwnd $changePortBtn
                        Wait-PortFeedback $hwnd 'MariaDbPort' '' $true $isDark $dpi "$tag-saved-port" $stateLog $OutputDirectory
                        $dbEdit = [RealLauncherWindow]::FindVisibleEditByParent($hwnd, 'MariaDbPort')
                        if ([RealLauncherWindow]::ReadEditText($dbEdit) -ne [string]$db2) { throw 'Saved MariaDB edit changed' }
                        Stop-PortBlocker $script:stateListener2; $script:stateListener2 = $null
                    }

                    $stateOverflows = @(Select-String -LiteralPath $stateLog -SimpleMatch 'Text overflow:' | ForEach-Object { $_.Line })
                    if ($stateOverflows.Count -gt 0) {
                        throw "Text overflow logged in state-capture window [$tag]: $($stateOverflows -join ' | ')"
                    }
                    if (!$signal.Set() -or !$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0) {
                        throw "State launcher [$tag] did not exit gracefully"
                    }
                } catch {
                    $stateCrash = Join-Path $statesFolder 'app/logs/crash.log'
                    if (Test-Path -LiteralPath $stateCrash) { Write-Host '--- app/logs/crash.log ---'; Get-Content -LiteralPath $stateCrash | Write-Host }
                    if (Test-Path -LiteralPath $stateLog) { Get-Content -LiteralPath $stateLog | Write-Host }
                    $failures.Add("states[$tag]: $_")
                    Write-Host "Real-window state capture failure [$tag]: $_"
                } finally {
                    Stop-PortBlocker $script:stateListener1; $script:stateListener1 = $null
                    Stop-PortBlocker $script:stateListener2; $script:stateListener2 = $null
                    if ($proc) {
                        if (!$proc.HasExited) { $proc.Kill(); [void] $proc.WaitForExit(15000) }
                        $proc.Dispose()
                    }
                    $signal.Dispose()
                }
            }
        }
    }

    # Additional 200% DPI NoticeBar + Settings status-line captures (RV-05 acceptance at 200%).
    foreach ($spec in $notice200Cases) {
        $theme = $spec.Theme; $lang = $spec.Lang; $dpi = 200; $isDark = $theme -eq 'dark'
        $tag = "$theme-$dpi-$lang"
        $registry.SetValue($preferenceName, [int] (!$isDark), [Microsoft.Win32.RegistryValueKind]::DWord)
        $settingsNav = Get-UiLabel $lang 'Settings'
        $closeSwitch = Get-UiLabel $lang 'CloseToTray'
        $dismissBtn = Get-UiLabel $lang 'Dismiss'
        $exitId = [Guid]::NewGuid().ToString('N')
        $signal = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::AutoReset, "Local\SimpleWAMP.CI.Exit.$exitId")
        $proc = $null
        try {
            if (Test-Path -LiteralPath $stateLog) { Remove-Item -LiteralPath $stateLog -Force }
            $p200 = @(Get-FreePorts 2)
            # Invalid root_directory={path} triggers real startup NoticeBar + fallback to {path}/root (no backdoor).
            Write-LauncherIni -Path $stateIni -ApachePort $p200[0] -MariaDbPort $p200[1] -RootDirectory '{path}' -Language $lang -Theme $theme -AutoStart 0
            $env:SIMPLEWAMP_TEST_DPI = '200'
            $proc = Start-Process -FilePath (Join-Path $statesFolder 'SimpleWAMP.exe') -WorkingDirectory $statesFolder `
                -ArgumentList @('--ci-exit-event', $exitId) -PassThru
            Wait-Until "200% NoticeBar window [$tag]" {
                $proc.Refresh()
                if ($proc.HasExited) { throw "200% NoticeBar launcher exited prematurely [$tag] (exit $($proc.ExitCode))" }
                $proc.MainWindowHandle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $stateLog) -and
                    (Select-String -LiteralPath $stateLog -SimpleMatch 'Warning:' -Quiet) -and
                    ([RealLauncherWindow]::FindVisibleButton($proc.MainWindowHandle, $dismissBtn, $true) -ne [IntPtr]::Zero)
            } -Seconds 30 -LogPath $stateLog -WatchPorts @($p200[0], $p200[1], 8080, 3307) -DiagTag $tag -DiagOutputDir $OutputDirectory
            $hwnd = $proc.MainWindowHandle
            Invoke-Button $hwnd $settingsNav
            Wait-Until "200% Settings with NoticeBar [$tag]" { [RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero }
            Invoke-Button $hwnd $closeSwitch
            Wait-Until "200% Applied logged with NoticeBar [$tag]" {
                (Select-String -LiteralPath $stateLog -SimpleMatch 'Settings applied' -Quiet) -and
                ([RealLauncherWindow]::FindVisibleButton($hwnd, $closeSwitch, $true) -ne [IntPtr]::Zero)
            }
            Start-Sleep -Milliseconds 120
            $fNotice200 = Join-Path $OutputDirectory "state-notice-settings-$tag.png"
            Save-WindowPng $hwnd $fNotice200 -TestDpi 200 -IsDark $isDark -ExtraLogicalHeight 28
            $ov200 = @(Select-String -LiteralPath $stateLog -SimpleMatch 'Text overflow:' | ForEach-Object { $_.Line })
            if ($ov200.Count -gt 0) { throw "Text overflow at 200% with NoticeBar [$tag]: $($ov200 -join ' | ')" }
            if (!$signal.Set() -or !$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0) { throw "200% NoticeBar launcher [$tag] did not exit gracefully" }
        } catch {
            $stateCrash = Join-Path $statesFolder 'app/logs/crash.log'
            if (Test-Path -LiteralPath $stateCrash) { Write-Host '--- app/logs/crash.log ---'; Get-Content -LiteralPath $stateCrash | Write-Host }
            if (Test-Path -LiteralPath $stateLog) { Get-Content -LiteralPath $stateLog | Write-Host }
            $failures.Add("notice200[$tag]: $_")
            Write-Host "Real-window 200% NoticeBar failure [$tag]: $_"
        } finally {
            if ($proc) {
                if (!$proc.HasExited) { $proc.Kill(); [void] $proc.WaitForExit(15000) }
                $proc.Dispose()
            }
            $signal.Dispose()
        }
    }

    if ($failures.Count) { throw ('Real-window checks failed: ' + ($failures -join '; ')) }
    Assert-RealWindowPngInventory $OutputDirectory
} finally {
    $env:SIMPLEWAMP_TEST_DPI = $oldTestDpi
    if ($hadPreference) { $registry.SetValue($preferenceName, $oldValue, $oldKind) }
    else { $registry.DeleteValue($preferenceName, $false) }
    $empty = $registry.SubKeyCount -eq 0 -and $registry.ValueCount -eq 0
    $registry.Dispose()
    if (!$hadPersonalizeKey -and $empty) { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($registryPath, $false) }
}
exit 0
