# Focused WinForms test against the same net48 executable used by the window scenarios.
param([Parameter(Mandatory)] [string] $LauncherExe)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $LauncherExe).Path)
$stripType = $assembly.GetType('SimpleWamp.App.Ui.TransientMessage', $true)
$kindType = $assembly.GetType('SimpleWamp.Core.SettingsStatusKind', $true)
$serverType = $assembly.GetType('SimpleWamp.Core.ServerKind', $true)
$draftType = [System.Nullable`1].MakeGenericType([type[]] @($serverType))

function Get-RequiredStripMember([type] $Owner, [string] $Name, [type[]] $ParameterTypes) {
    $flags = [Reflection.BindingFlags]'Instance, NonPublic, ExactBinding'
    $signature = "$($Owner.FullName).$Name($(@($ParameterTypes | ForEach-Object { $_.ToString() }) -join ', '))"
    if ($Name -eq '.ctor') { $member = $Owner.GetConstructor($flags, $null, $ParameterTypes, $null) }
    else { $member = $Owner.GetMethod($Name, $flags, $null, $ParameterTypes, $null) }
    if ($null -eq $member) { throw "Expected lifecycle member not found: $signature" }
    return $member
}

function Invoke-StripMember([Reflection.MethodBase] $Member, [object] $Target, [hashtable] $Arguments) {
    $parameters = $Member.GetParameters()
    if ($Arguments.Count -ne $parameters.Length) { throw "Wrong argument count for lifecycle member $Member" }
    $values = [object[]]::new($parameters.Length)
    foreach ($parameter in $parameters) {
        if (!$Arguments.ContainsKey($parameter.Name)) { throw "Missing '$($parameter.Name)' for lifecycle member $Member" }
        $argument = $Arguments[$parameter.Name]
        if ($null -eq $argument) { continue } # Preserve the null entry in the object array.
        # Reflection does not perform PowerShell's automatic PSObject unwrapping.
        $value = $argument.PSObject.BaseObject
        if ($parameter.ParameterType -eq [string]) { $value = [string] $value }
        if ($parameter.ParameterType -eq [int]) { $value = [int] $value }
        $values[$parameter.Position] = $value
    }
    if ($Member -is [Reflection.ConstructorInfo]) { return $Member.Invoke($values) }
    $instance = $null
    if ($null -ne $Target) { $instance = $Target.PSObject.BaseObject }
    return $Member.Invoke($instance, $values)
}

$clockState = @{ Now = [TimeSpan]::Zero }
$clock = [Func[TimeSpan]] { $clockState.Now }
$ctor = Get-RequiredStripMember $stripType '.ctor' ([type[]] @([Func[TimeSpan]]))
$show = Get-RequiredStripMember $stripType 'SetMessage' ([type[]] @($kindType, [string], $draftType))
$expire = Get-RequiredStripMember $stripType 'OnExpiryTick' ([type[]] @([object], [EventArgs]))
$close = Get-RequiredStripMember $stripType 'BeginClosing' ([type[]] @([string]))
$clear = Get-RequiredStripMember $stripType 'PageChanged' ([type[]] @([bool]))
$strip = Invoke-StripMember $ctor $null @{ clock = $clock }

function Assert-StripName([string] $Expected, [string] $Phase) {
    if ($strip.AccessibleRole -ne [Windows.Forms.AccessibleRole]::StaticText -or
        $strip.AccessibleName -cne $Expected -or $strip.AccessibilityObject.Name -cne $Expected -or
        $strip.Text -cne $Expected) {
        throw "Status strip did not expose the displayed name during $Phase"
    }
}

try {
    [void] $strip.Handle
    Assert-StripName '' 'initial state'
    [void] (Invoke-StripMember $show $strip @{ kind = [Enum]::Parse($kindType, 'Valid'); message = 'Ready to apply'; draftService = $null })
    Assert-StripName 'Ready to apply' 'show'
    [void] (Invoke-StripMember $clear $strip @{ leavingEditor = $false })
    Assert-StripName '' 'clear'

    [void] (Invoke-StripMember $show $strip @{ kind = [Enum]::Parse($kindType, 'Applied'); message = 'Applied'; draftService = $null })
    $clockState.Now = [TimeSpan]::FromSeconds(3)
    [void] (Invoke-StripMember $expire $strip @{ sender = $null; e = [EventArgs]::Empty })
    Assert-StripName 'Applied' 'before expiration'
    $clockState.Now = [TimeSpan]::FromSeconds(4)
    [void] (Invoke-StripMember $expire $strip @{ sender = $null; e = [EventArgs]::Empty })
    Assert-StripName '' 'after expiration'

    [void] (Invoke-StripMember $close $strip @{ message = 'Closing...' })
    [void] (Invoke-StripMember $show $strip @{ kind = [Enum]::Parse($kindType, 'Error'); message = 'Late error'; draftService = $null })
    [void] (Invoke-StripMember $clear $strip @{ leavingEditor = $false })
    Assert-StripName 'Closing...' 'closing'
    Write-Host 'PASS: status strip accessible name follows the displayed message'
} finally { $strip.Dispose() }

# Localize the same two control instances en -> cs -> en, without rebuilding the page.
$packageFolder = Split-Path -Parent (Resolve-Path -LiteralPath $LauncherExe).Path
$pageType = $assembly.GetType('SimpleWamp.App.Ui.SettingsPage', $true)
$settingsType = $assembly.GetType('SimpleWamp.Core.LauncherSettings', $true)
$localizerType = $assembly.GetType('SimpleWamp.Core.Localizer', $true)
$pickerType = $assembly.GetType('SimpleWamp.App.Ui.IFolderPicker', $true)
$probeType = $assembly.GetType('SimpleWamp.Core.PortProbeResult', $true)
$probeCallbackType = [Func`3].MakeGenericType([type[]] @($serverType, [int], $probeType))
$pageCtor = Get-RequiredStripMember $pageType '.ctor' ([type[]] @([string], $settingsType, $localizerType, $pickerType, $probeCallbackType, [Action[string]]))
$sync = Get-RequiredStripMember $pageType 'SyncFromSettings' ([type[]] @($settingsType, $localizerType))
$localize = $localizerType.GetMethod('Load', [type[]] @([string], [string]))
$settings = [Activator]::CreateInstance($settingsType)
$english = Invoke-StripMember $localize $null @{ folder = $packageFolder; code = 'en' }
$czech = Invoke-StripMember $localize $null @{ folder = $packageFolder; code = 'cs' }
$page = Invoke-StripMember $pageCtor $null @{
    folder = $packageFolder; initial = $settings; localizer = $english; folderPicker = $null; probePort = $null; probeLog = $null
}
try {
    foreach ($phase in @(@{ Code = 'en'; Names = $english; Expected = 'Confirm port' },
        @{ Code = 'cs'; Names = $czech; Expected = 'Potvrdit port' },
        @{ Code = 'en'; Names = $english; Expected = 'Confirm port' })) {
        $settings.Language = $phase.Code
        [void] (Invoke-StripMember $sync $page @{ settings = $settings; localizer = $phase.Names })
        foreach ($controlName in 'ApachePortBoxConfirm', 'MariaDbPortBoxConfirm') {
            $buttons = @($page.Controls.Find($controlName, $false))
            if ($buttons.Count -ne 1) { throw "Expected one $controlName on Settings" }
            $button = $buttons[0]
            [void] $button.Handle
            if ($button.AccessibleName -cne $phase.Expected -or $button.AccessibilityObject.Name -cne $phase.Expected -or
                $button.Text -cne $phase.Expected) {
                throw "$controlName did not expose '$($phase.Expected)' through both accessibility and the HWND caption"
            }
        }
    }
    Write-Host 'PASS: both port confirm buttons expose their localized names after language changes'
} finally { $page.Dispose() }

# Paint the same About control twice. Compare actual ink rectangles, not its fixed
# outer control bounds: leaking vertical centering into GDI+ changes the text run.
function Get-AboutIdentityInkBounds([Drawing.Bitmap] $Bitmap, [int] $Scale, [int] $Rgb) {
    $left = $Bitmap.Width; $top = $Bitmap.Height; $right = -1; $bottom = -1
    $nameHeight = 22 * $Scale
    $tagHeight = 16 * $Scale
    $titleY = 9 * $Scale + [int][Math]::Floor((65 * $Scale - $nameHeight - $tagHeight) / 2)
    for ($y = [Math]::Max(0, $titleY - $tagHeight); $y -lt ($titleY + $nameHeight); $y++) {
        for ($x = 80 * $Scale; $x -lt [Math]::Min($Bitmap.Width, 300 * $Scale); $x++) {
            if (($Bitmap.GetPixel($x, $y).ToArgb() -band 0xFFFFFF) -ne $Rgb) { continue }
            $left = [Math]::Min($left, $x); $top = [Math]::Min($top, $y)
            $right = [Math]::Max($right, $x); $bottom = [Math]::Max($bottom, $y)
        }
    }
    if ($right -lt $left -or $bottom -lt $top) { throw "About text ink not found at scale $Scale (RGB=$Rgb)" }
    return [Drawing.Rectangle]::FromLTRB($left, $top, ($right + 1), ($bottom + 1))
}

$aboutType = $assembly.GetType('SimpleWamp.App.Ui.AboutPage', $true)
$themeType = $assembly.GetType('SimpleWamp.App.UiTheme', $true)
$aboutCtor = Get-RequiredStripMember $aboutType '.ctor' ([type[]] @([string], [string], [Action[string]]))
$themeCtor = Get-RequiredStripMember $themeType '.ctor' ([type[]] @([bool]))
$aboutLayout = Get-RequiredStripMember $aboutType 'ApplyLayout' ([type[]] @($themeType, [double], $localizerType))
$lightTheme = Invoke-StripMember $themeCtor $null @{ dark = $false }
foreach ($scale in 1, 2) {
    $about = Invoke-StripMember $aboutCtor $null @{ folder = $packageFolder; phpBranch = ''; dispatch = $null }
    $first = [Drawing.Bitmap]::new((459 * $scale), (262 * $scale))
    $second = [Drawing.Bitmap]::new($first.Width, $first.Height)
    try {
        $bounds = [Drawing.Rectangle]::new(0, 0, $first.Width, $first.Height)
        $about.Size = $bounds.Size
        [void] (Invoke-StripMember $aboutLayout $about @{ palette = $lightTheme; uiScale = [double] $scale; localizer = $english })
        $alignment = [Drawing.StringFormat]::GenericTypographic.LineAlignment
        $trimming = [Drawing.StringFormat]::GenericTypographic.Trimming
        $flags = [Drawing.StringFormat]::GenericTypographic.FormatFlags
        $about.DrawToBitmap($first, $bounds)
        $about.DrawToBitmap($second, $bounds)
        if ([Drawing.StringFormat]::GenericTypographic.LineAlignment -ne $alignment -or
            [Drawing.StringFormat]::GenericTypographic.Trimming -ne $trimming -or
            [Drawing.StringFormat]::GenericTypographic.FormatFlags -ne $flags) {
            throw 'Painting About mutated the shared typographic format'
        }
        foreach ($rgb in 0x1B2230, 0x5B6577) {
            $firstInk = Get-AboutIdentityInkBounds $first $scale $rgb
            $secondInk = Get-AboutIdentityInkBounds $second $scale $rgb
            if ($firstInk -ne $secondInk) { throw "About ink moved between paints at scale $scale`: $firstInk -> $secondInk" }
        }
    } finally { $second.Dispose(); $first.Dispose(); $about.Dispose() }
}
Write-Host 'PASS: repeated About paints preserve title and version layout and shared format'
