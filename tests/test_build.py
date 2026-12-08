import contextlib
import hashlib
import io
from importlib import import_module
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import warnings
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'build'))
build = import_module('build')


class BuildModeTests(unittest.TestCase):
    def test_default_db_password_is_documented_and_pma_asks_for_it(self):
        self.assertEqual('simplew', build.ROOT_PASSWORD)
        templates = ROOT / 'build/templates'
        self.assertIn('root / simplew', (templates / 'config.inc.php').read_text(encoding='utf-8'))
        self.assertIn("['auth_type'] = 'cookie'", (templates / 'config.inc.php').read_text(encoding='utf-8'))
        self.assertIn('heslo simplew', (templates / 'README-package.txt').read_text(encoding='utf-8'))
        self.assertIn('initial password: simplew', (templates / 'new/README-package.txt').read_text(encoding='utf-8'))

    @unittest.skipUnless(shutil.which('php'), 'requires PHP CLI')
    def test_pma_picks_up_saved_db_port_without_restarting_php(self):
        with tempfile.TemporaryDirectory() as work:
            root = pathlib.Path(work)
            src = root / 'source'
            src.mkdir()
            for new in (True, False):
                out = root / str(new)
                (out / 'settings').mkdir(parents=True)
                build.build_pma(src, out, new_launcher=new)
                ini = out / 'settings/simplewamp.ini'
                for port in ('3307', '4321', '65536'):
                    ini.write_text(f'[servers]\nmariadb_port={port}\n', encoding='utf-8')
                    code = 'require $argv[1]; echo $cfg["Servers"][1]["port"];'
                    actual = subprocess.check_output(['php', '-r', code, str(out / 'phpmyadmin/config.inc.php')], text=True)
                    self.assertEqual(port if new and port != '65536' else '', actual)

    def assert_rejected_before_upstream(self, exe, message, *args):
        stderr = io.StringIO()
        argv = ['build.py', '--launcher', 'new', '--launcher-exe', str(exe), *args]
        with patch.object(sys, 'argv', argv), contextlib.redirect_stderr(stderr), \
             patch.object(build, 'resolve_sources', side_effect=AssertionError('Contacted upstream')) as resolve:
            with self.assertRaises(SystemExit) as exit_info:
                build.main()
            resolve.assert_not_called()
        self.assertEqual(exit_info.exception.code, 2)
        self.assertIn(message, stderr.getvalue())

    def test_new_mode_checks_launcher_before_contacting_upstream(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            exe = pathlib.Path(temp) / 'SimpleWAMP.exe'
            for has_exe in (False, True):
                with self.subTest(has_exe=has_exe):
                    if has_exe:
                        exe.touch()
                    self.assert_rejected_before_upstream(exe, 'Launcher executable and .config are required',
                                                         '--cache', temp)

    def test_package_name_must_be_one_portable_folder_name(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            exe = pathlib.Path(temp) / 'SimpleWAMP.exe'
            exe.touch()
            exe.with_suffix('.exe.config').touch()
            for name in ('', '.', '..', 'two/folders', r'two\folders', 'two:folders'):
                with self.subTest(name=name):
                    self.assert_rejected_before_upstream(exe, '--name must be a single folder name',
                                                         '--cache', temp, '--name', name)

    def test_new_mode_does_not_accept_legacy_zip(self):
        p = subprocess.run([sys.executable, str(ROOT / 'build/build.py'), '--launcher', 'new',
                            '--usbw-zip', 'unused.zip'], capture_output=True, text=True, timeout=5)
        self.assertEqual(p.returncode, 2)
        self.assertIn('--usbw-zip is only for the legacy launcher', p.stderr)

    def test_archive_has_portable_names_and_explicit_empty_directories(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            package = pathlib.Path(temp) / 'Package With Spaces'
            (package / 'apache2/logs').mkdir(parents=True)
            (package / 'php').mkdir()
            (package / 'php/php.ini').write_text('data', encoding='utf-8')
            archive = build.archive_package(str(package), package.name)
            with zipfile.ZipFile(archive) as z:
                self.assertEqual(set(z.namelist()), {'Package With Spaces/', 'Package With Spaces/apache2/',
                                 'Package With Spaces/apache2/logs/', 'Package With Spaces/php/',
                                 'Package With Spaces/php/php.ini'})


class DownloadTests(unittest.TestCase):
    def test_stale_ca_is_fetched_and_verified_once(self):
        expected = b'fresh root CA fixture'
        digest = hashlib.sha256(expected).hexdigest()
        with tempfile.TemporaryDirectory() as cache:
            ca = pathlib.Path(cache) / 'cacert.pem'
            ca.write_bytes(b'old root CA')
            with patch.object(build, 'fetch', return_value=expected) as fetch:
                path, sha = build.download('https://unused.invalid/cacert.pem', cache, ca.name, digest,
                                           refresh_mismatch=True)
                self.assertEqual((path, sha), (str(ca), digest))
                self.assertEqual(ca.read_bytes(), expected)
                fetch.assert_called_once()
                build.download('https://unused.invalid/cacert.pem', cache, ca.name, digest, refresh_mismatch=True)
                fetch.assert_called_once()

    def test_mismatch_in_cached_non_ca_component_stops_without_refetching(self):
        digest = hashlib.sha256(b'expected').hexdigest()
        with tempfile.TemporaryDirectory() as cache, patch.object(build, 'fetch', return_value=b'expected') as fetch:
            archive = pathlib.Path(cache) / 'php.zip'
            archive.write_bytes(b'wrong cached contents')
            with self.assertRaisesRegex(SystemExit, 'SHA-256 mismatch for php\\.zip'):
                build.download('https://unused.invalid/php.zip', cache, archive.name, digest)
            fetch.assert_not_called()

    def test_mismatch_on_fresh_download_is_not_accepted(self):
        digest = hashlib.sha256(b'expected').hexdigest()
        with tempfile.TemporaryDirectory() as cache, patch.object(build, 'fetch', return_value=b'unexpected') as fetch:
            with self.assertRaisesRegex(SystemExit, 'SHA-256 mismatch'):
                build.download('https://unused.invalid/cacert.pem', cache, 'cacert.pem', digest, refresh_mismatch=True)
            self.assertFalse((pathlib.Path(cache) / 'cacert.pem').exists())
            fetch.assert_called_once()


class WindowsScriptTests(unittest.TestCase):
    script = ROOT / 'tests/test_windows.ps1'

    def test_windows_script_ends_with_explicit_success(self):
        last_line = self.script.read_text(encoding='utf-8').rstrip().splitlines()[-1]
        self.assertEqual(last_line, 'exit 0')

    def test_windows_script_parses_offline(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        for script in ('test_windows.ps1', 'test_windows_ui.ps1', 'test_windows_smoke.ps1'):
            with self.subTest(script=script):
                result = subprocess.run(
                    [pwsh, '-NoProfile', '-NonInteractive', '-Command',
                     '$tokens = $errors = $null; '
                     '[void][System.Management.Automation.Language.Parser]::ParseFile('
                     f"'./tests/{script}', [ref]$tokens, [ref]$errors); "
                     'if ($errors) { $errors | Out-String; exit 1 }'],
                    cwd=ROOT, capture_output=True, text=True, timeout=30,
                )
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)


    def test_screenshot_matrix_requires_all_czech_and_english_names(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        with tempfile.TemporaryDirectory() as temp:
            directory = pathlib.Path(temp)
            for lang in ('en', 'cs'):
                for theme in ('light', 'dark'):
                    for dpi in (100, 150, 200):
                        for page in ('general', 'settings', 'about'):
                            (directory / f'{page}-{theme}-{dpi}-{lang}.png').touch()
            args = [pwsh, '-NoProfile', '-NonInteractive', '-File', str(self.script), '-ScreenshotDirectory', temp]
            result = subprocess.run(args, capture_output=True, text=True, timeout=30)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            (directory / 'settings-dark-200-cs.png').rename(directory / 'unexpected.png')
            result = subprocess.run(args, capture_output=True, text=True, timeout=30)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('settings-dark-200-cs.png', result.stderr)

    def test_dark_combo_popup_check_ignores_only_outside_rounded_corners(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"foreach ($name in @('Test-ComboPopupOutsideRoundedCorner', 'Assert-ComboPopupPixels')) { "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing function ' + $name) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"}; "
            r"function New-DarkPopup([int]$w, [int]$h, [int]$dpi) { "
            r"  $buf = [int[]]::new($w * $h); "
            r"  $r = [int][Math]::Round(6.0 * ($dpi / 100.0)); "
            r"  for ($y = 0; $y -lt $h; $y++) { "
            r"    for ($x = 0; $x -lt $w; $x++) { "
            r"      $isEdge = ($x -eq 0 -or $x -eq ($w - 1) -or $y -eq 0 -or $y -eq ($h - 1)); "
            r"      $buf[$y * $w + $x] = if ($isEdge) { 0x8490A1 } else { 0x252932 }; "
            r"    } "
            r"  }; "
            r"  foreach ($pt in @(@(0,0), @(1,0), @(0,1), @(($r - 1),0), @(0,($r - 1)))) { "
            r"    $cx, $cy = $pt; "
            r"    $buf[$cy * $w + $cx] = 0xFFFFFF; "
            r"    $buf[$cy * $w + ($w - 1 - $cx)] = 0xFFFFFF; "
            r"    $buf[($h - 1 - $cy) * $w + $cx] = 0xFFFFFF; "
            r"    $buf[($h - 1 - $cy) * $w + ($w - 1 - $cx)] = 0xFFFFFF; "
            r"  }; "
            r"  return ,$buf; "
            r"}; "
            r"function Assert-Throws([scriptblock]$Body, [string]$Pattern) { "
            r"  $threw = $false; "
            r"  try { & $Body } catch { $threw = $true; if ($_.Exception.Message -notmatch $Pattern) { throw ('Unexpected error: ' + $_.Exception.Message) } }; "
            r"  if (!$threw) { throw ('Expected failure matching: ' + $Pattern) }; "
            r"}; "
            r"foreach ($case in @(@(101,76,100), @(101,54,100), @(152,115,150), @(152,82,150), @(201,152,200))) { "
            r"  $w, $h, $dpi = $case; "
            r"  $midX = [int][Math]::Floor($w / 2); $midY = [int][Math]::Floor($h / 2); "
            r"  $buf = New-DarkPopup $w $h $dpi; "
            r"  Assert-ComboPopupPixels $w $h $buf $true $dpi ('dark-' + $dpi + '.png'); "
            r"  $interior = [int[]]$buf.Clone(); $interior[$midY * $w + $midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $interior $true $dpi 'interior.png' } 'Near-white pixel \(255,255,255\)'; "
            r"  $topMid = [int[]]$buf.Clone(); $topMid[$midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $topMid $true $dpi 'top-edge.png' } ('at \(' + $midX + ',0\)'); "
            r"  $botMid = [int[]]$buf.Clone(); $botMid[($h - 1) * $w + $midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $botMid $true $dpi 'bot-edge.png' } ('at \(' + $midX + ',' + ($h - 1) + '\)'); "
            r"  $belowLast = [int[]]$buf.Clone(); $belowLast[($h - 4) * $w + $midX] = 0xFFFFFF; "
            r"  Assert-Throws { Assert-ComboPopupPixels $w $h $belowLast $true $dpi 'below-last.png' } 'Near-white pixel'; "
            r"}; "
            r"$b100 = New-DarkPopup 101 76 100; "
            r"$b100[2 * 101 + 2] = 0xFFFFFF; "
            r"Assert-Throws { Assert-ComboPopupPixels 101 76 $b100 $true 100 'inner-corner.png' } 'at \(2,2\)'; "
            r"$bEdgeStart = New-DarkPopup 101 76 100; "
            r"$bEdgeStart[6] = 0xFFFFFF; "
            r"Assert-Throws { Assert-ComboPopupPixels 101 76 $bEdgeStart $true 100 'edge-start.png' } 'at \(6,0\)'; "
            r"Write-Host 'PASS: dark combo popup rounded-corner pixel check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=60,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: dark combo popup rounded-corner pixel check', result.stdout)

    def test_real_window_inventory_includes_language_dropdowns_and_rail_tone_check(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        with tempfile.TemporaryDirectory() as temp:
            ps_driver = (
                r"$ErrorActionPreference = 'Stop'; "
                r"$tokens = $errors = $null; "
                r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
                r"if ($errors) { throw ($errors | Out-String) }; "
                r"$text = [IO.File]::ReadAllText('./tests/test_windows_ui.ps1'); "
                r"$m = [regex]::Match($text, '(?ms)^# Shared scenario matrix;.*?^function Assert-RealWindowPngInventory.*?^\}'); "
                r"if (!$m.Success) { throw 'Inventory block not found' }; "
                r". ([scriptblock]::Create($m.Value)); "
                r"foreach ($fnName in @('Test-RailIconTonePixel', 'Get-RailStatusIconRects', 'Test-RailSampleStable')) { "
                r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fnName }, $true); "
                r"  if ($null -eq $fn) { throw ('Missing ' + $fnName) }; "
                r"  . ([scriptblock]::Create($fn.Extent.Text)); "
                r"}; "
                r"$expected = @(Get-ExpectedRealWindowPngs); "
                r"$langDrops = @($expected | Where-Object { $_ -like 'dropdown-lang-*' }); "
                r"if ($langDrops.Count -ne 8) { throw ('Expected 8 language dropdown PNGs, got ' + $langDrops.Count) }; "
                r"$restartOvers = @($expected | Where-Object { $_ -like 'overview-restart-*' }); "
                r"if ($restartOvers.Count -ne 8) { throw ('Expected 8 overview-restart PNGs, got ' + $restartOvers.Count) }; "
                f"$dir = '{temp}'; "
                r"foreach ($name in $expected) { [IO.File]::WriteAllBytes((Join-Path $dir $name), [byte[]]@(1)) }; "
                r"Assert-RealWindowPngInventory $dir; "
                r"Remove-Item (Join-Path $dir 'dropdown-lang-dark-150-cs.png') -Force; "
                r"$threw = $false; try { Assert-RealWindowPngInventory $dir } catch { $threw = $true }; "
                r"if (!$threw) { throw 'Inventory should fail when a language dropdown PNG is missing' }; "
                r"[IO.File]::WriteAllBytes((Join-Path $dir 'dropdown-lang-dark-150-cs.png'), [byte[]]@(1)); "
                r"Remove-Item (Join-Path $dir 'overview-restart-dark-150-cs.png') -Force; "
                r"$threw = $false; try { Assert-RealWindowPngInventory $dir } catch { $threw = $true }; "
                r"if (!$threw) { throw 'Inventory should fail when an overview-restart PNG is missing' }; "
                r"foreach ($rgb in @(@(56,183,98), @(60,203,106), @(86,210,126), @(81,209,122))) { "
                r"  if (!(Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green')) { throw ('Expected green for ' + ($rgb -join ',')) }; "
                r"  if (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red') { throw ('Unexpected red for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(214,64,65), @(239,68,68), @(241,93,93))) { "
                r"  if (!(Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red')) { throw ('Expected red for ' + ($rgb -join ',')) }; "
                r"  if (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green') { throw ('Unexpected green for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(245,168,0), @(249,203,102), @(160,116,18))) { "
                r"  if (!(Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'amber')) { throw ('Expected amber for ' + ($rgb -join ',')) }; "
                r"  if ((Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red') -or (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green')) { throw ('Unexpected red/green for amber ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(33,37,44), @(255,255,255), @(169,178,192), @(107,114,128), @(245,168,0), @(56,189,248))) { "
                r"  if ((Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'green') -or (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'red')) { throw ('Unexpected tone match for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($rgb in @(@(33,37,44), @(255,255,255), @(169,178,192), @(107,114,128), @(239,68,68), @(60,203,106), @(56,189,248))) { "
                r"  if (Test-RailIconTonePixel $rgb[0] $rgb[1] $rgb[2] 'amber') { throw ('Unexpected amber match for ' + ($rgb -join ',')) }; "
                r"}; "
                r"foreach ($scale in @(1.0, 1.25, 1.5, 2.0)) { "
                r"  foreach ($extraH in @(0, 28)) { "
                r"    $ch = [int][Math]::Round((289 + $extraH) * $scale); "
                r"    $r = Get-RailStatusIconRects 8 31 $ch $scale; "
                r"    $railW = [int][Math]::Round(48 * $scale); "
                r"    $iconSz = [int][Math]::Round(16 * $scale); "
                r"    $iconGap = [int][Math]::Round(7 * $scale); "
                r"    $bottomPad = [int][Math]::Round(9 * $scale); "
                r"    $dbY = $ch - $bottomPad - $iconSz; $apY = $dbY - $iconGap - $iconSz; "
                r"    $ix = [int][Math]::Floor(($railW - 1 - $iconSz) / 2); "
                r"    if ($r.Apache.Left -gt (8 + $ix) -or $r.Apache.Right -lt (8 + $ix + $iconSz)) { throw ('Apache X rect miss at scale ' + $scale) }; "
                r"    if ($r.Apache.Top -gt (31 + $apY) -or $r.Apache.Bottom -lt (31 + $apY + $iconSz)) { throw ('Apache Y rect miss at scale ' + $scale + ' extra ' + $extraH) }; "
                r"    if ($r.Db.Top -gt (31 + $dbY) -or $r.Db.Bottom -lt (31 + $dbY + $iconSz)) { throw ('Db Y rect miss at scale ' + $scale + ' extra ' + $extraH) }; "
                r"    if ($r.Apache.Bottom -ge $r.Db.Top) { throw ('Apache and Db rects overlap at scale ' + $scale) }; "
                r"  } "
                r"}; "
                r"if (Test-RailSampleStable $null @{ Apache = 47; Db = 86 } 8) { throw 'Null previous must not be stable' }; "
                r"if (Test-RailSampleStable @{ Apache = 0; Db = 86 } @{ Apache = 0; Db = 86 } 8) { throw 'Zero apache must not be stable' }; "
                r"if (Test-RailSampleStable @{ Apache = 0; Db = 86 } @{ Apache = 47; Db = 86 } 8) { throw 'Changing sample must not be stable' }; "
                r"if (!(Test-RailSampleStable @{ Apache = 47; Db = 86 } @{ Apache = 47; Db = 86 } 8)) { throw 'Two identical valid samples must be stable' }; "
                r"Write-Host ('PASS: inventory (' + $expected.Count + ') and rail icon tone checks')"
            )
            result = subprocess.run(
                [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
                cwd=ROOT, capture_output=True, text=True, timeout=60,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn('PASS: inventory (165) and rail icon tone checks', result.stdout)

    def test_about_logo_face_check_accepts_midtone_light_and_rejects_dark_and_overly_light(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"foreach ($name in @('Get-RelativeLuminance', 'Assert-AboutLogoFace')) { "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing function ' + $name) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"}; "
            r"Assert-AboutLogoFace 23 34 60 $true 'dark-mid.png'; "
            r"Assert-AboutLogoFace 32 34 66 $true 'dark-62.png'; "
            r"Assert-AboutLogoFace 52 67 101 $false 'light-mid.png'; "
            r"Assert-AboutLogoFace 52 57 94 $false 'light-62.png'; "
            r"Assert-AboutLogoFace 25 59 91 $false 'light-start.png'; "
            r"foreach ($bad in @(@(23,34,60,$false,'dark-mid-in-light'), @(32,34,66,$false,'dark-62-in-light'), @(99,105,148,$false,'r3d-light-in-light'), @(165,177,230,$false,'r3c-light-in-light'), @(52,67,101,$true,'light-mid-in-dark'), @(52,57,94,$true,'light-62-in-dark'))) { "
            r"  $threw = $false; "
            r"  try { Assert-AboutLogoFace $bad[0] $bad[1] $bad[2] $bad[3] $bad[4] } catch { $threw = $true }; "
            r"  if (!$threw) { throw ('Expected rejection for ' + $bad[4]) }; "
            r"}; "
            r"Write-Host 'PASS: about logo face luminance check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: about logo face luminance check', result.stdout)

    def test_transient_message_band_anchors_bottom_with_10px_margin_and_clamps_tight(self):
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-TransientMessageBand' }, $true); "
            r"if ($null -eq $fn) { throw 'Missing Get-TransientMessageBand' }; "
            r". ([scriptblock]::Create($fn.Extent.Text)); "
            r"$cases = @(@(289,1.0,0,262,279,289,10), @(317,1.0,28,262,279,289,10), "
            r"  @(434,1.5,0,393,419,434,15), @(476,1.5,28,393,419,434,15), "
            r"  @(578,2.0,0,524,558,578,20), @(634,2.0,28,524,558,578,20)); "
            r"foreach ($c in $cases) { "
            r"  $b = Get-TransientMessageBand $c[0] $c[1] $c[2]; "
            r"  if ($b.Top -ne $c[3] -or $b.Bottom -ne $c[4] -or $b.StripBottom -ne $c[5] -or $b.BottomMarginPx -ne $c[6]) { "
            r"    throw ('Unexpected bottom band at scale ' + $c[1] + ': ' + $b.Top + '..' + $b.Bottom + ' (margin ' + $b.BottomMarginPx + ')') }; "
            r"}; "
            r"$tight = Get-TransientMessageBand 20 1.0 0; "
            r"if ($tight.Top -ne 0 -or $tight.Bottom -ne 10 -or $tight.BottomMarginPx -ne 10) { "
            r"  throw ('Expected tight clamp 0..10 (margin 10), got ' + $tight.Top + '..' + $tight.Bottom) }; "
            r"Write-Host 'PASS: transient message bottom-anchored band check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: transient message bottom-anchored band check', result.stdout)

    def test_mariadb_restart_log_check_and_altroot_probe(self):
        ui_script = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='utf-8')
        self.assertTrue(ui_script.isascii(), 'tests/test_windows_ui.ps1 must stay pure ASCII')
        self.assertIn("Join-Path $folder 'root/r3b-db-default.php'", ui_script)
        self.assertIn("Join-Path $altRoot 'r3b-db-default.php'", ui_script)
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Assert-MariaDbRestartLog' }, $true); "
            r"if ($null -eq $fn) { throw 'Missing Assert-MariaDbRestartLog' }; "
            r". ([scriptblock]::Create($fn.Extent.Text)); "
            r"function Assert-Throws([scriptblock]$Body, [string]$Pattern) { "
            r"  $threw = $false; "
            r"  try { & $Body } catch { $threw = $true; if ($_.Exception.Message -notmatch $Pattern) { throw ('Unexpected error: ' + $_.Exception.Message) } }; "
            r"  if (!$threw) { throw ('Expected failure matching: ' + $Pattern) }; "
            r"}; "
            r"$before = @("
            r"  '2026-12-07 11:58:35 +00:00 Apache: started PID 3316, port 64323',"
            r"  '2026-12-07 11:58:35 +00:00 MariaDB: started PID 1248, port 64324',"
            r"  '2026-12-07 11:58:37 +00:00 MariaDB: stopped gracefully',"
            r"  '2026-12-07 11:58:37 +00:00 MariaDB: started PID 4500, port 64326',"
            r"  '2026-12-07 11:58:37 +00:00 MariaDB: ready on 127.0.0.1:64326',"
            r"  '2026-12-07 11:58:48 +00:00 Apache: started PID 7596, port 64325',"
            r"  '2026-12-07 11:58:48 +00:00 Apache: ready on 127.0.0.1:64325'"
            r"); "
            r"$goodDelta = @("
            r"  '2026-12-07 11:58:48 +00:00 MariaDB: restarting',"
            r"  '2026-12-07 11:58:48 +00:00 MariaDB: stopped gracefully',"
            r"  '2026-12-07 11:58:49 +00:00 MariaDB: started PID 2556, port 64326',"
            r"  '2026-12-07 11:58:49 +00:00 MariaDB: ready on 127.0.0.1:64326'"
            r"); "
            r"$info = Assert-MariaDbRestartLog $before ($before + $goodDelta) 64326; "
            r"if ($info.ApachePid -ne '7596' -or $info.OldMariaDbPid -ne '4500' -or $info.NewMariaDbPid -ne '2556') { throw 'Unexpected PID summary' }; "
            r"Assert-Throws { Assert-MariaDbRestartLog $before $before 64326 } 'did not record any new lines'; "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $goodDelta + @('2026-12-07 11:58:49 +00:00 Apache: signaled ap7596_restart')) 64326 } 'unexpectedly touched Apache'; "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $goodDelta + @('2026-12-07 11:58:49 +00:00 Apache: started PID 9999, port 64325')) 64326 } 'changed Apache PID'; "
            r"$samePid = @($goodDelta[0], $goodDelta[1], '2026-12-07 11:58:49 +00:00 MariaDB: started PID 4500, port 64326', $goodDelta[3]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $samePid) 64326 } 'PID did not change'; "
            r"$noGraceful = @($goodDelta[0], $goodDelta[2], $goodDelta[3]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $noGraceful) 64326 } 'graceful stop'; "
            r"$noReady = @($goodDelta[0], $goodDelta[1], $goodDelta[2]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $noReady) 64326 } 'did not log ready'; "
            r"$wrongPort = @($goodDelta[0], $goodDelta[1], '2026-12-07 11:58:49 +00:00 MariaDB: started PID 2556, port 64324', $goodDelta[3]); "
            r"Assert-Throws { Assert-MariaDbRestartLog $before ($before + $wrongPort) 64326 } 'instead of 64326'; "
            r"Write-Host 'PASS: MariaDB restart log check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: MariaDB restart log check', result.stdout)

    def test_fixed_client_width_clamps_only_above_os_tracking_limit(self):
        ui_script = (ROOT / 'tests/test_windows_ui.ps1').read_text(encoding='utf-8')
        self.assertTrue(ui_script.isascii(), 'tests/test_windows_ui.ps1 must stay pure ASCII')
        self.assertIn('Assert-FixedClientSize $client.Right $client.Bottom $frameWidth $expectedW $expectedH $TestDpi $trackWidth $workWidth', ui_script)
        self.assertNotIn('$expectedW + $frameWidth -gt $workWidth', ui_script)
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"$tokens = $errors = $null; "
            r"$ast = [System.Management.Automation.Language.Parser]::ParseFile('./tests/test_windows_ui.ps1', [ref]$tokens, [ref]$errors); "
            r"if ($errors) { throw ($errors | Out-String) }; "
            r"foreach ($name in @('Get-ExpectedFixedClientWidth', 'Assert-FixedClientSize')) { "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing function ' + $name) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"}; "
            r"function Assert-Throws([scriptblock]$Body, [string]$Pattern) { "
            r"  $threw = $false; "
            r"  try { & $Body 6>$null } catch { $threw = $true; if ($_.Exception.Message -notmatch $Pattern) { throw ('Unexpected error: ' + $_.Exception.Message) } }; "
            r"  if (!$threw) { throw ('Expected failure matching: ' + $Pattern) }; "
            r"}; "
            # Case 1: R3f 200% model 1014, frame 16 -> model outer 1030 <= tracking 1044 (even though > work area 1024) -> exact 1014, no clamp log.
            r"$fit = Get-ExpectedFixedClientWidth 1014 16 1044; "
            r"if ($fit.Width -ne 1014 -or $fit.Clamped -or $fit.ModelOuter -ne 1030) { throw ('Unexpected fit result: ' + ($fit | ConvertTo-Json -Compress)) }; "
            r"$fitLog = @(Assert-FixedClientSize 1014 578 16 1014 578 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if ($fitLog.Count -ne 0) { throw ('Unexpected clamp log when model fits: ' + ($fitLog -join '; ')) }; "
            r"$fitNoticeLog = @(Assert-FixedClientSize 1014 634 16 1014 634 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if ($fitNoticeLog.Count -ne 0) { throw ('Unexpected clamp log for NoticeBar when model fits: ' + ($fitNoticeLog -join '; ')) }; "
            # Boundary: model 1028 + frame 16 = 1044 == tracking 1044 -> exact 1028, not clamped.
            r"$edge = Get-ExpectedFixedClientWidth 1028 16 1044; "
            r"if ($edge.Width -ne 1028 -or $edge.Clamped -or $edge.ModelOuter -ne 1044) { throw ('Unexpected boundary result: ' + ($edge | ConvertTo-Json -Compress)) }; "
            r"$edgeLog = @(Assert-FixedClientSize 1028 578 16 1028 578 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if ($edgeLog.Count -ne 0) { throw ('Unexpected clamp log at exact tracking boundary: ' + ($edgeLog -join '; ')) }; "
            # Case 2: model 1040, frame 16 -> model outer 1056 > tracking 1044 -> expect 1028, logs clamp.
            r"$clamped = Get-ExpectedFixedClientWidth 1040 16 1044; "
            r"if ($clamped.Width -ne 1028 -or !$clamped.Clamped -or $clamped.ModelOuter -ne 1056) { throw ('Unexpected clamped result: ' + ($clamped | ConvertTo-Json -Compress)) }; "
            r"$clampLog = @(Assert-FixedClientSize 1028 578 16 1040 578 200 1044 1024 6>&1 | ForEach-Object { $_.ToString() }); "
            r"if (($clampLog -join ' ') -notmatch 'clamped by runner screen: 1040 -> 1028 px') { throw ('Missing clamp log: ' + ($clampLog -join '; ')) }; "
            # Mutants when model fits (1014): any width or height deviation MUST fail.
            r"Assert-Throws { Assert-FixedClientSize 1008 578 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1008x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1013 578 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1013x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1015 578 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1015x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1014 577 16 1014 578 200 1044 1024 } 'Expected fixed client 1014x578, got 1014x577'; "
            r"Assert-Throws { Assert-FixedClientSize 1014 633 16 1014 634 200 1044 1024 } 'Expected fixed client 1014x634, got 1014x633'; "
            # Mutants when model is clamped (1040 -> 1028): wrong width or wrong height MUST fail.
            r"Assert-Throws { Assert-FixedClientSize 1008 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1008x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1027 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1027x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1029 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1029x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1040 578 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1040x578'; "
            r"Assert-Throws { Assert-FixedClientSize 1028 577 16 1040 578 200 1044 1024 } 'Expected fixed client 1028x578, got 1028x577'; "
            r"Assert-Throws { Get-ExpectedFixedClientWidth 1014 -1 1044 } 'Invalid negative non-client frame width'; "
            r"Write-Host 'PASS: fixed client width tracking-limit clamp check'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: fixed client width tracking-limit clamp check', result.stdout)

    def test_windows_scripts_read_ini_with_shared_readwrite_delete(self):
        for name in ('test_windows_ui.ps1', 'test_windows.ps1', 'test_windows_smoke.ps1'):
            text = (ROOT / 'tests' / name).read_text(encoding='utf-8')
            self.assertTrue(text.isascii(), f'tests/{name} must stay pure ASCII')
            for line in text.splitlines():
                if re.search(r'(Select-String|Get-Content|ReadAllText|ReadAllLines|ReadLines).*\$(ini|currentIni|legacyIni|matrixIni|stateIni)\b', line):
                    self.fail(f'Direct non-shared INI read in tests/{name}: {line.strip()}')
                if re.search(r'(Select-String|Get-Content|ReadAllText|ReadAllLines|ReadLines).*simplewamp\.ini', line):
                    self.fail(f'Direct non-shared simplewamp.ini read in tests/{name}: {line.strip()}')
        pwsh = shutil.which('pwsh')
        if pwsh is None:
            self.skipTest('pwsh not available')
        ps_driver = (
            r"$ErrorActionPreference = 'Stop'; "
            r"foreach ($script in @('./tests/test_windows_ui.ps1', './tests/test_windows.ps1')) { "
            r"  $tokens = $errors = $null; "
            r"  $ast = [System.Management.Automation.Language.Parser]::ParseFile($script, [ref]$tokens, [ref]$errors); "
            r"  if ($errors) { throw ($errors | Out-String) }; "
            r"  $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Read-IniShared' }, $true); "
            r"  if ($null -eq $fn) { throw ('Missing Read-IniShared in ' + $script) }; "
            r"  if ($fn.Extent.Text -notmatch 'FileShare]::ReadWrite.*FileShare]::Delete') { throw ('Read-IniShared missing ReadWrite|Delete in ' + $script) }; "
            r"  . ([scriptblock]::Create($fn.Extent.Text)); "
            r"  if ($script -like '*test_windows_ui.ps1') { "
            r"    $tfn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Test-IniPatternShared' }, $true); "
            r"    if ($null -eq $tfn) { throw 'Missing Test-IniPatternShared' }; "
            r"    . ([scriptblock]::Create($tfn.Extent.Text)); "
            r"  }; "
            r"}; "
            r"$tmp = [IO.Path]::GetTempFileName(); "
            r"try { "
            r"  [IO.File]::WriteAllText($tmp, ('[servers]' + [char]13 + [char]10 + 'apache_port=8080' + [char]13 + [char]10 + '[launcher]' + [char]10 + 'language=cs' + [char]10)); "
            r"  $rw = [IO.File]::Open($tmp, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)); "
            r"  try { "
            r"    $txt = Read-IniShared $tmp; "
            r"    if ($txt -notmatch 'language=cs') { throw 'Read-IniShared missed content' }; "
            r"    if (!(Test-IniPatternShared $tmp '^apache_port=8080$')) { throw 'Test-IniPatternShared missed CRLF match' }; "
            r"    if (!(Test-IniPatternShared $tmp '^language=cs$')) { throw 'Test-IniPatternShared missed LF match' }; "
            r"    if (Test-IniPatternShared $tmp '^language=en$') { throw 'Test-IniPatternShared false positive' }; "
            r"  } finally { $rw.Dispose() }; "
            r"  if (Test-IniPatternShared ($tmp + '.missing') '^language=cs$') { throw 'Missing file must return false' }; "
            r"} finally { if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force } }; "
            r"Write-Host 'PASS: shared INI readers verified'"
        )
        result = subprocess.run(
            [pwsh, '-NoProfile', '-NonInteractive', '-Command', ps_driver],
            cwd=ROOT, capture_output=True, text=True, timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('PASS: shared INI readers verified', result.stdout)


class WindowsRootHardeningTests(unittest.TestCase):
    def run_hardening(self, invalid_label=None, invalid_result=None):
        def client(args, **kwargs):
            sql = kwargs.get('input') or ''
            if 'FROM mysql.user' in sql and 'CONCAT' in sql:
                output = "'mariadb.sys'@'localhost'\n'root'@'localhost'\n''@'local host'\n"
            elif 'SELECT VERSION()' in sql:
                output = '11.4.14-MariaDB\troot@127.0.0.1\n'
            else:
                output = ''
            if '--skip-password' in args:
                label = 'empty password'
            elif '--password=' + build.ROOT_PASSWORD not in args:
                label = 'wrong password'
            else:
                return subprocess.CompletedProcess(args, 0, output, '')
            code, error = invalid_result if label == invalid_label and invalid_result is not None else (1, 'ERROR 1045 (28000): denied')
            return subprocess.CompletedProcess(args, code, output, error)

        with patch.object(build.subprocess, 'run', side_effect=client) as run, \
             contextlib.redirect_stdout(io.StringIO()) as log:
            if invalid_label is None:
                build.harden_windows_root('mariadb bin', 33407)
            else:
                with self.assertRaisesRegex(SystemExit, f'{invalid_label}.*expected access denied'):
                    build.harden_windows_root('mariadb bin', 33407)
        return run.call_args_list, log.getvalue()

    def test_build_verifies_both_rejections_after_replacing_root_accounts(self):
        calls, log = self.run_hardening()
        sql_index, sql = next((i, c.kwargs['input']) for i, c in enumerate(calls)
                              if 'FLUSH PRIVILEGES;' in c.kwargs.get('input', ''))
        self.assertIn("DROP USER ''@'local host';", sql)
        self.assertIn("DROP USER 'root'@'localhost';", sql)
        self.assertNotIn("DROP USER 'mariadb.sys'@'localhost';", sql)
        for host in ('localhost', '127.0.0.1', '::1'):
            self.assertIn(f"CREATE USER 'root'@'{host}' IDENTIFIED VIA mysql_native_password", sql)
            self.assertIn(f"GRANT ALL PRIVILEGES ON *.* TO 'root'@'{host}' WITH GRANT OPTION;", sql)
        self.assertIn("DELETE FROM mysql.db WHERE Host='' AND User='PUBLIC';", sql)
        self.assertIn("DELETE FROM mysql.global_priv WHERE Host='' AND User='PUBLIC';", sql)
        self.assertIn('DROP DATABASE IF EXISTS test;', sql)
        self.assertIn('diagnostic', log)
        self.assertNotIn(build.ROOT_PASSWORD, log)
        for credential in ('--skip-password', '--password=incorrect-ci-test-password'):
            self.assertEqual(len([c for c in calls[:sql_index] if credential in c.args[0]]), 1)
            self.assertEqual(len([c for c in calls[sql_index:] if credential in c.args[0]]), 1)
        admin = calls[-1].args[0]
        self.assertEqual(os.path.basename(admin[0]), 'mariadb-admin.exe')
        self.assertEqual(admin[-1], 'shutdown')
        self.assertIn('--protocol=TCP', admin)
        self.assertIn('--port=33407', admin)

    def test_build_does_not_accept_success_or_transport_error_as_authentication_rejection(self):
        for label in ('wrong password', 'empty password'):
            for result in ((0, ''), (1, "ERROR 2003 (HY000): Can't connect")):
                with self.subTest(label=label, result=result):
                    calls, _ = self.run_hardening(label, result)
                    self.assertFalse(any('shutdown' in call.args[0] for call in calls))


class OfflinePackageTests(unittest.TestCase):
    @staticmethod
    def fake_sources(cache):
        # A PE-shaped stub with no imports and linker version 0.0, enough for the real staging checks.
        pe = bytearray(320)
        pe[0x3c] = 0x40
        pe[0x58:0x5a] = b'\x0b\x01'
        packages = {
            'apache': {'bin/httpd.exe': pe, 'conf/mime.types': 'text/plain txt',
                       'LICENSE.txt': 'Apache license', 'NOTICE.txt': 'Apache notice',
                       **{f'modules/mod_{m}.so': pe for m in build.APACHE_MODULES}},
            'php': {'php.exe': pe, 'php8apache2_4.dll': pe, 'license.txt': 'PHP license',
                    'php.ini-development': ';error_log = error.log\n', 'php.ini-production': '; PHP\n',
                    **{f'ext/php_{e}.dll': pe for e in build.PHP_EXTENSIONS}},
            'mariadb': {**{f'bin/{tool}.exe': pe for tool in
                           ('mariadbd', 'mariadb-admin', 'mariadb', 'mariadb-dump', 'mariadb-install-db')},
                        'share/english/errmsg.sys': 'messages', 'share/charsets/Index.xml': '<charsets/>'},
            'mariadb_linux': {'scripts/mariadb-install-db': 'not executable'},
            'pma': {'index.php': '<?php echo "phpMyAdmin";'},
        }
        for key, files in packages.items():
            with zipfile.ZipFile(cache / f'{key}.zip', 'w') as archive:
                for name, data in files.items():
                    archive.writestr(f'{key}/{name}', data)
        (cache / 'cacert.pem').write_bytes(b'CA bundle fixture')
        (cache / 'vcredist.exe').write_bytes(pe)
        names = {**{key: f'{key}.zip' for key in packages}, 'cacert': 'cacert.pem', 'vcredist': 'vcredist.exe'}
        return {key: {'version': '1.2.3', 'name': name, 'url': 'https://unused.invalid/' + name,
                      'sha256': hashlib.sha256((cache / name).read_bytes()).hexdigest()}
                for key, name in names.items()}

    def test_new_package_layout_without_network(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'tests') as temp:
            temp = pathlib.Path(temp)
            cache = temp / '.cache'
            cache.mkdir()
            sources = self.fake_sources(cache)
            exe = temp / 'Launcher fixture.exe'
            exe.write_bytes(b'launcher fixture')
            exe.with_suffix('.exe.config').write_bytes(b'config fixture')
            argv = ['build.py', '--launcher', 'new', '--launcher-exe', str(exe),
                    '--cache', str(cache), '--out', str(temp), '--name', 'Offline package']

            def fake_vc_runtime(_installer, dest):
                pathlib.Path(dest).mkdir()
                for dll in build.VC_DLLS:
                    (pathlib.Path(dest) / dll).write_bytes((cache / 'vcredist.exe').read_bytes())
                return (14, 52, 0, 0)

            # Only upstream resolution, VC extraction and DB bootstrap are replaced;
            # downloading from cache, extraction, staging and ZIP creation are real.
            # Several pre-existing bare reads in the build script emit CPython ResourceWarnings.
            with warnings.catch_warnings(action='ignore', category=ResourceWarning), \
                 patch.object(sys, 'argv', argv), contextlib.redirect_stdout(io.StringIO()), \
                 patch.object(build, 'resolve_sources', return_value=sources), \
                 patch.object(build, 'fetch', side_effect=AssertionError('Network is forbidden')), \
                 patch.object(build, 'extract_vc_runtime', side_effect=fake_vc_runtime), \
                 patch.object(build, 'init_datadir', return_value='fixture DB') as init_linux, \
                 patch.object(build, 'init_datadir_windows', return_value='fixture DB') as init_windows:
                build.main()
            if os.name == 'nt':
                init_windows.assert_called_once()
                init_linux.assert_not_called()
            else:
                init_linux.assert_called_once()
                init_windows.assert_not_called()

            with zipfile.ZipFile(temp / 'Offline package.zip') as archive:
                files = {item.filename.removeprefix('Offline package/'): archive.read(item)
                         for item in archive.infolist() if not item.is_dir()}
                self.assertIn('Offline package/logs/', archive.namelist())
            for name in ('apache2/bin/httpd.exe', 'mysql/bin/mariadbd.exe', 'LICENSE', 'THIRD-PARTY.md', 'GUIDE.md', 'GUIDE.cs.md',
                         'root/index.php', 'settings/httpd.conf', 'settings/my.ini', 'settings/php.ini'):
                self.assertIn(name, files)
            guide_en = files['GUIDE.md'].decode('utf-8')
            guide_cs = files['GUIDE.cs.md'].decode('utf-8')
            self.assertIn('Manual component swap', guide_en)
            self.assertIn('Ruční výměna komponent', guide_cs)
            self.assertNotRegex(guide_en, r'(?i)<img\b|!\[')
            self.assertNotRegex(guide_cs, r'(?i)<img\b|!\[')
            self.assertEqual({name for name in files if name.startswith('lang/')}, {'lang/cs.ini', 'lang/en.ini'})
            self.assertNotIn('settings/simplewamp.ini', files)
            self.assertEqual(files['SimpleWAMP.exe'], b'launcher fixture')
            self.assertEqual(files['SimpleWAMP.exe.config'], b'config fixture')
            self.assertIn('error_log = "{path}/apache2/logs/php_error.log"',
                          files['settings/php.ini'].decode('utf-8').splitlines())
            for name, data in files.items():
                with self.subTest(file=name):
                    basename = pathlib.PurePosixPath(name).name.lower()
                    self.assertFalse(basename.startswith('usbwebserver'))
                    self.assertFalse(basename.endswith('_usbwv8.exe'))
                    if name == 'THIRD-PARTY.md':
                        data = data.replace(b'Legacy packaging is a separate compatibility mode and uses the '
                                            b'original user-supplied USBWebserver distribution under its own terms.', b'')
                    self.assertNotRegex(data.lower(), rb'eltima|border-it')


class BrandArtworkGeneratorTests(unittest.TestCase):
    def test_app_ico_matches_big_logo_and_tray_svgs(self):
        artwork_dir = ROOT / 'launcher/App/Artwork'
        sys.path.insert(0, str(artwork_dir))
        try:
            gen = import_module('generate')
        finally:
            sys.path.remove(str(artwork_dir))
        expected_ico, expected_png = gen.render_ico_bytes(
            artwork_dir / 'logo-big.svg', include_256=True, small_tray_dir=artwork_dir / 'tray')
        self.assertEqual((artwork_dir / 'app.ico').read_bytes(), expected_ico)
        self.assertEqual((artwork_dir / 'app.png').read_bytes(), expected_png)
        # Verify ICO frame directory: 16/20/24/32 (tray) + 40/48/64/256 (logo-big).
        import struct
        count = struct.unpack_from('<HHH', expected_ico, 0)[2]
        dims = [256 if expected_ico[6 + i * 16] == 0 else expected_ico[6 + i * 16] for i in range(count)]
        self.assertEqual(dims, [16, 20, 24, 32, 40, 48, 64, 256])
        import zlib
        for i, size in enumerate(dims):
            width, height, _, _, planes, bits, length, offset = struct.unpack_from('<BBBBHHII', expected_ico, 6 + 16 * i)
            self.assertEqual((width, height, planes, bits), (size % 256, size % 256, 1, 32))
            frame = expected_ico[offset:offset + length]
            if size == 256:
                self.assertEqual(frame[:8], b'\x89PNG\r\n\x1a\n')
                index, idat = 8, bytearray()
                while index < len(frame):
                    length, chunk = struct.unpack_from('>I4s', frame, index)
                    payload = frame[index + 8:index + 8 + length]
                    if chunk == b'IHDR':
                        self.assertEqual(struct.unpack('>IIBBBBB', payload), (size, size, 8, 6, 0, 0, 0))
                    if chunk == b'IDAT':
                        idat.extend(payload)
                    index += 12 + length
                stride = 1 + size * 4
                png_rows = zlib.decompress(idat)
                self.assertEqual(len(png_rows), size * stride)
                self.assertEqual(png_rows[::stride], bytes(size))  # unfiltered RGBA rows
                alpha = [png_rows[y * stride + 1 + x * 4 + 3] for y in range(size) for x in range(size)]
            else:
                self.assertEqual(struct.unpack_from('<IiiHHI', frame), (40, size, 2 * size, 1, 32, 0))
                mask_stride = ((size + 31) // 32) * 4
                self.assertEqual(len(frame), 40 + size * (size * 4 + mask_stride))
                self.assertEqual(frame[40 + size * size * 4:], bytes(size * mask_stride))
                alpha = [frame[40 + ((size - 1 - y) * size + x) * 4 + 3] for y in range(size) for x in range(size)]
            self.assertEqual([alpha[0], alpha[size - 1], alpha[-size], alpha[-1]], [0] * 4)
            if size <= 32:
                for y in (size // 5, size * 9 // 20, size * 7 // 10):
                    self.assertEqual(alpha[size * y + size // 2], 255)
                    self.assertEqual(alpha[size * y], 0)
            else:
                self.assertEqual(alpha[(size * 60 // 256) * size + size // 2], 255)
        # Verify gradient sampling on logo-big.svg at 64px (left=cyan, mid=blue, right=purple).
        big64 = gen.raster(artwork_dir / 'logo-big.svg', 64)
        self.assertEqual(len(big64), 64 * 64 * 4)
        self.assertEqual(big64[3], 0)
        tray_svgs = sorted((artwork_dir / 'tray').glob('tray3_*.svg'))
        self.assertEqual(len(tray_svgs), 8)
        for svg in tray_svgs:
            px = gen.raster(svg, 16)
            self.assertEqual(len(px), 16 * 16 * 4)
        with tempfile.TemporaryDirectory() as temp:
            custom = pathlib.Path(temp) / 'custom.svg'
            custom.write_text(
                '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">'
                '<defs><linearGradient id="g" x1="0%" y1="0%" x2="100%" y2="0%">'
                '<stop offset="0%" stop-color="#48DBFA"/><stop offset="50%" stop-color="#627FF3"/>'
                '<stop offset="100%" stop-color="#AF6AF3"/></linearGradient></defs>'
                '<path d="M8 8 H56 V56 H8 Z" fill="url(#g)"/>'
                '</svg>', encoding='utf-8')
            pixels = gen.raster(custom, 64)
            self.assertEqual(len(pixels), 64 * 64 * 4)
            mid = (32 * 64 + 32) * 4
            self.assertEqual(pixels[mid + 3], 255)
            self.assertTrue(abs(pixels[mid] - 0x62) <= 4 and abs(pixels[mid + 1] - 0x7F) <= 4 and abs(pixels[mid + 2] - 0xF3) <= 4)

    def test_built_exe_icon_resource_has_transparent_32bpp_frames(self):
        exe = ROOT / 'launcher/App/bin/Release/net48/SimpleWAMP.exe'
        if not exe.is_file():
            dotnet = shutil.which('dotnet') or str(pathlib.Path.home() / '.dotnet/dotnet')
            if not pathlib.Path(dotnet).is_file():
                self.skipTest('SimpleWAMP.exe not built and dotnet not available')
            subprocess.check_call([dotnet, 'build', str(ROOT / 'launcher/App/App.csproj'), '-c', 'Release'])
        sys.path.insert(0, str(ROOT / 'tests'))
        try:
            pe_icons = import_module('pe_icons')
        finally:
            sys.path.remove(str(ROOT / 'tests'))
        groups = pe_icons.extract_exe_icons(exe)
        self.assertGreaterEqual(len(groups), 1, 'No RT_GROUP_ICON found in SimpleWAMP.exe')
        _, frames = groups[0]
        dims = [f.width for f in frames]
        self.assertEqual(dims, [16, 20, 24, 32, 40, 48, 64, 256])
        for frame in frames:
            with self.subTest(size=frame.width):
                w, h = frame.width, frame.height
                self.assertEqual(w, h)
                self.assertEqual(frame.planes, 1)
                self.assertEqual(frame.bit_count, 32)
                self.assertEqual(frame.dib_bit_count, 32)
                self.assertEqual(len(frame.rgba), w * h * 4)
                if not frame.is_png:
                    mask_stride = ((w + 31) // 32) * 4
                    self.assertEqual(len(frame.and_mask), mask_stride * h)
                    self.assertEqual(frame.and_mask, bytes(mask_stride * h), 'Non-zero AND mask on 32bpp BGRA frame')
                # Corners must be fully transparent.
                corners = [frame.rgba[(y * w + x) * 4 + 3] for x, y in ((0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1))]
                self.assertEqual(corners, [0, 0, 0, 0])
                # No opaque dark tile covering the frame perimeter.
                perimeter_opaque = sum(
                    1 for y in range(h) for x in range(w)
                    if (x in (0, w - 1) or y in (0, h - 1)) and frame.rgba[(y * w + x) * 4 + 3] > 0
                )
                self.assertEqual(perimeter_opaque, 0)
                # Bars/logo must contain opaque pixels and transparent exterior.
                if w <= 32:
                    for y in (w // 5, w * 9 // 20, w * 7 // 10):
                        self.assertEqual(frame.rgba[(y * w + w // 2) * 4 + 3], 255)
                        self.assertEqual(frame.rgba[(y * w) * 4 + 3], 0)
                else:
                    self.assertEqual(frame.rgba[((w * 60 // 256) * w + w // 2) * 4 + 3], 255)

    def test_window_and_tray_icons_use_dpi_aware_wm_seticon_and_alpha_dib(self):
        main_window = (ROOT / 'launcher/App/MainWindow.cs').read_text(encoding='utf-8')
        brand_icons = (ROOT / 'launcher/App/BrandIcons.cs').read_text(encoding='utf-8')
        self.assertIn('GetSystemMetricsForDpi', main_window)
        self.assertIn('WmSetIcon = 0x0080', main_window)
        self.assertIn('CreateAppIconHandle', main_window)
        self.assertIn('CreateIconIndirect', brand_icons)
        self.assertNotIn('GetHicon', brand_icons)


if __name__ == '__main__':
    unittest.main()
