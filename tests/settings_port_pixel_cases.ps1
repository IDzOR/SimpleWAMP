# Replay synthetic Windows field and strip pixels without GDI or a real window.
$fails = [Collections.Generic.List[string]]::new()
$W = 120; $H = 50; $L = 10; $T = 5; $FW = 100; $FH = 30
$pal = @{ light = @{ amber = 0xE3A93A; field = 0xFFFFFF; page = 0xF1F4F8; green = 0x15803D; red = 0xC62828; accent = 0x4F46E5; ctl = 0xB8C3D2; other = 0x9D793D };
          dark  = @{ amber = 0x9D793D; field = 0x252932; page = 0x262A32; green = 0x79E5A0; red = 0xFF9B9E; accent = 0x8B93FF; ctl = 0x8490A1; other = 0xE3A93A } }
function Mix($a, $b, $t) { $r = 0; foreach ($s in 16, 8, 0) { $r = $r -bor ([int]([Math]::Round((($a -shr $s) -band 255) * $t + (($b -shr $s) -band 255) * (1 - $t))) -shl $s) }; $r }
foreach ($dark in $false, $true) {
    $p = if ($dark) { $pal.dark } else { $pal.light }
    $new = { $px = [int[]]::new($W * $H); [array]::Fill($px, $p.page)
             for ($y = $T; $y -lt $T + $FH; $y++) { for ($x = $L; $x -lt $L + $FW; $x++) { $px[$y * $W + $x] = $p.field } }; ,$px }
    function Run($px, [bool]$d) { $rd = { param($x, $y) $px[$y * $W + $x] }; Test-AmberPortBorder $rd $L $T $FW $FH $d }
    function Paint($px, [int[]]$rows, [int]$x0, [int]$x1, [int]$c) { foreach ($y in $rows) { for ($x = $x0; $x -lt $x1; $x++) { $px[$y * $W + $x] = $c } } }
    $tag = "dark=$dark"
    $top = $T; $bot = $T + $FH - 1
    # GOOD
    $px = & $new; Paint $px @($top, ($top+1)) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($bot, ($bot-1)) ($L+5) ($L+$FW-5) $p.amber
    if (!(Run $px $dark)) { $fails.Add("G1 exact amber rejected $tag") }
    $px = & $new; Paint $px @($top) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($top+1) ($L+5) ($L+$FW-5) (Mix $p.amber $p.field 0.5)
    Paint $px @($bot) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($bot-1) ($L+5) ($L+$FW-5) (Mix $p.amber $p.field 0.5)
    if (!(Run $px $dark)) { $fails.Add("G2 AA 1.5px amber rejected $tag") }
    $px = & $new; Paint $px @($top) ($L+20) ($L+$FW-20) $p.amber; Paint $px @($bot) ($L+20) ($L+$FW-20) $p.amber
    if (!(Run $px $dark)) { $fails.Add("G3 single row amber over middle section rejected $tag") }
    $near = Mix $p.amber $p.field 0.75
    $px = & $new; Paint $px @($top) ($L+5) ($L+$FW-5) $near; Paint $px @($bot) ($L+5) ($L+$FW-5) $near
    if (!(Run $px $dark)) { $fails.Add("G4 75% antialiased edge rejected $tag") }
    # BAD
    foreach ($bad in 'ctl', 'green', 'red', 'accent', 'other', 'page', 'field') {
        $px = & $new; Paint $px @($top, ($top+1)) ($L+5) ($L+$FW-5) $p.$bad; Paint $px @($bot, ($bot-1)) ($L+5) ($L+$FW-5) $p.$bad
        if (Run $px $dark) { $fails.Add("B1 accepted $bad border $tag") }
    }
    $px = & $new; Paint $px @($top, ($top+1)) ($L+5) ($L+$FW-5) $p.amber
    if (Run $px $dark) { $fails.Add("B2 accepted top only $tag") }
    $px = & $new; Paint $px @($bot, ($bot-1)) ($L+5) ($L+$FW-5) $p.amber
    if (Run $px $dark) { $fails.Add("B3 accepted bottom only $tag") }
    $px = & $new
    for ($y = $T; $y -lt $T + $FH; $y++) { foreach ($x in $L, ($L+1), ($L+$FW-1), ($L+$FW-2)) { $px[$y * $W + $x] = $p.amber } }
    if (Run $px $dark) { $fails.Add("B4 accepted vertical sides only $tag") }
    $px = & $new; Paint $px (($T+3)..($T+$FH-4)) $L ($L+$FW) $p.amber   # amber fill, border not amber
    if (Run $px $dark) { $fails.Add("B5 accepted amber fill without border $tag") }
    $px = & $new; Paint $px @($top+3) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($bot-3) ($L+5) ($L+$FW-5) $p.amber
    if (Run $px $dark) { $fails.Add("B6 accepted amber one pixel outside 3-row window $tag") }
    # 3-row thick amber on only 1/3 of the sampled columns (hit counting must be per column)
    $px = & $new; Paint $px @($top, ($top+1), ($top+2)) ($L+25) ($L+25+17) $p.amber; Paint $px @($bot, ($bot-1), ($bot-2)) ($L+25) ($L+25+17) $p.amber
    if (Run $px $dark) { $fails.Add("B7 accepted 1/3 coverage with 3-row stroke $tag") }
    # coverage just under half of the sampled span (50 columns => need 25)
    $px = & $new; Paint $px @($top) ($L+25) ($L+25+24) $p.amber; Paint $px @($bot) ($L+25) ($L+25+24) $p.amber
    if (Run $px $dark) { $fails.Add("B8 accepted 24/50 coverage $tag") }
    $px = & $new; Paint $px @($top) ($L+25) ($L+25+25) $p.amber; Paint $px @($bot) ($L+25) ($L+25+25) $p.amber
    if (!(Run $px $dark)) { $fails.Add("G5 rejected 25/50 coverage (boundary) $tag") }
    # amber only outside the sampled middle (corner regions) must not count
    $px = & $new; Paint $px @($top, ($top+1)) $L ($L+24) $p.amber; Paint $px @($bot, ($bot-1)) $L ($L+24) $p.amber
    Paint $px @($top, ($top+1)) ($L+76) ($L+$FW) $p.amber; Paint $px @($bot, ($bot-1)) ($L+76) ($L+$FW) $p.amber
    if (Run $px $dark) { $fails.Add("B9 accepted amber only in corner zones $tag") }
    # one channel off by 30
    $off = $p.amber + (30 -shl 8); if ((($p.amber -shr 8) -band 255) + 30 -gt 255) { $off = $p.amber - (30 -shl 8) }
    $px = & $new; Paint $px @($top) ($L+5) ($L+$FW-5) $off; Paint $px @($bot) ($L+5) ($L+$FW-5) $off
    if (Run $px $dark) { $fails.Add("B10 accepted G channel off by 30 $tag") }
    # one channel off by 30 only in R / only in B
    foreach ($sh in 16, 0) { $o2 = $p.amber + (30 -shl $sh); if ((($p.amber -shr $sh) -band 255) + 30 -gt 255) { $o2 = $p.amber - (30 -shl $sh) }
        $px = & $new; Paint $px @($top) ($L+5) ($L+$FW-5) $o2; Paint $px @($bot) ($L+5) ($L+$FW-5) $o2
        if (Run $px $dark) { $fails.Add("B11 accepted channel(shift $sh) off by 30 $tag") } }

    # window-position probes
    $px = & $new; Paint $px @($top+2) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($bot-2) ($L+5) ($L+$FW-5) $p.amber
    if (!(Run $px $dark)) { $fails.Add("G6 amber at innermost row of 3-row window rejected $tag") }
    $px = & $new; Paint $px @($top+4) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($bot-4) ($L+5) ($L+$FW-5) $p.amber
    if (Run $px $dark) { $fails.Add("B12 accepted amber 5px inside the border $tag") }
    $px = & $new; Paint $px @($top-1) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($bot-3) ($L+5) ($L+$FW-5) $p.amber
    if (Run $px $dark) { $fails.Add("B13 accepted amber just outside the 3-row windows $tag") }
    $px = & $new; Paint $px @($top) ($L+51) ($L+76) $p.amber; Paint $px @($bot) ($L+51) ($L+76) $p.amber
    if (Run $px $dark) { $fails.Add("B14 accepted 24/50 sampled cols + 1 col right of sampled span $tag") }
    $px = & $new; Paint $px @($top) ($L+24) ($L+49) $p.amber; Paint $px @($bot) ($L+24) ($L+49) $p.amber
    if (Run $px $dark) { $fails.Add("B15 accepted 24/50 sampled cols + 1 col left of sampled span $tag") }
    $px = & $new; Paint $px @($top+4) ($L+5) ($L+$FW-5) $p.amber; Paint $px @($bot+1) ($L+5) ($L+$FW-5) $p.amber
    if (Run $px $dark) { $fails.Add("B16 accepted amber 5px inside top and just below the field bottom $tag") }
}
# status pixel
foreach ($c in @(@(154,90,0,$false,$true), @(255,211,123,$true,$true), @(198,40,40,$false,$false), @(255,155,158,$true,$false), @(21,128,61,$false,$false), @(121,229,160,$true,$false),
                 @(169,178,192,$true,$false), @(91,101,119,$false,$false), @(255,255,255,$false,$false), @(255,255,255,$true,$false), @(241,244,248,$false,$false), @(38,42,50,$true,$false), @(236,239,244,$true,$false), @(27,34,48,$false,$false))) {
    if ((Test-AmberStatusPixel $c[0] $c[1] $c[2] $c[3]) -ne $c[4]) { $fails.Add("S status pixel $($c[0..3] -join ',') expected $($c[4])") }
}

foreach ($c in @(@(141,100,50,$true,$true), @(139,100,50,$true,$false), @(200,181,100,$true,$false), @(200,180,100,$true,$true), @(200,150,128,$true,$false), @(200,150,127,$true,$true),
                 @(239,200,100,$false,$true), @(240,200,100,$false,$false), @(200,182,100,$false,$false), @(200,181,100,$false,$true), @(200,150,130,$false,$false), @(200,150,129,$false,$true), @(200,150,100,$false,$true), @(250,250,250,$true,$false))) {
    if ((Test-AmberStatusPixel $c[0] $c[1] $c[2] $c[3]) -ne $c[4]) { $fails.Add("S2 status boundary $($c[0..3] -join ',') expected $($c[4])") }
}
if ($fails.Count) { throw ($fails -join [Environment]::NewLine) }
