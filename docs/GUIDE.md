# SimpleWAMP — User & Technical Guide

**English** · [Čeština](GUIDE.cs.md)

Portable local development environment for Windows 10 (1903+) and Windows 11 x64: Apache, PHP, MariaDB, phpMyAdmin, and a native WinForms launcher on .NET Framework 4.8. No installation required.

## Running on Windows

1. Extract the full ZIP archive into a writable folder and launch `SimpleWAMP.exe`.
2. Web runs at <http://localhost:8080/> and phpMyAdmin at <http://localhost:8080/phpmyadmin/>. Database: `127.0.0.1:3307`, user `root`, initial password `simplew`. By default both servers listen only on loopback. Do not expose the stack to the network with the default password; it is intended for local development, not production.
3. In **Overview** (left icon rail; two non-interactive status icons at the bottom of the rail show the state of Apache and MariaDB) you can start and stop each server independently. A green badge means running, amber means transitioning, unresponsive, or a port conflict (with a **Change port** button right inside the card), and grey means stopped. From Overview you can also open localhost, phpMyAdmin, the web root folder, and **Logs**. Both Apache and MariaDB have a manual restart button (visible only while running without a port conflict; restarts only that server; restarting from Overview shows no bottom status message — progress is shown by the **Restarting…** pill on the card and the blue rail icon). Log files larger than 10 MiB are rotated to `.1` before start.

### Settings

In **Settings** you can change ports, the web root folder, language (Czech / English), theme, and startup or close behaviour. There is no Save button: switches and dropdowns apply immediately, while ports and the web root apply on **Enter** or focus loss (only when valid). Ports must be distinct and within 1–65535; the web root must be an existing directory. Leaving an invalid field restores the last saved value and briefly reports the revert at the bottom right. Choosing a folder inside the package stores a relative path (e.g. `root_directory={path}/root`) so the package remains movable. Changes update `settings/simplewamp.ini`, regenerate runtime configs, and restart only the affected running server: changing the Apache port restarts Apache, changing the web root gracefully reloads Apache, and changing the MariaDB port restarts MariaDB and gracefully reloads a running Apache (so PHP picks up the new `mysqli.default_port`). Language, theme, startup, and tray options never restart servers. When editing configs manually, edit templates inside `settings/`, not generated runtime files inside component folders.

### Manual component swap

Versions shown in **About** are read directly from the actual files (`httpd.exe`, `php.exe`, `mariadbd.exe`, `phpmyadmin/RELEASE-DATE-*` or `Version.php`/`package.json`, `vcruntime140.dll`); `BUILD-INFO.txt` is only a fallback. On startup the launcher verifies the required package files (`apache2/bin/httpd.exe`, `php/php.exe`, `php/ext`, `mysql/bin/mariadbd.exe`, `phpmyadmin/index.php`) and reports any missing parts clearly.

- **What to replace (always after stopping both servers and exiting the launcher):** binaries/files in `apache2/` (keep your own logs if desired), `php/`, `mysql/bin/` and `mysql/share/`, `phpmyadmin/` (delete the old `phpmyadmin/` folder before extracting the new version, keeping `config.inc.php`), and if needed the bundled VC++ runtime DLLs (`vcruntime140.dll`, `vcruntime140_1.dll`, `msvcp140.dll`) in `apache2/bin/`, `php/`, and `mysql/bin/`.
- **Never overwrite:** `mysql/data/` (your databases), `root/` (your projects), `settings/` (templates and `simplewamp.ini`), and `logs/`.
- **Branch compatibility:** stay on the same major/minor branch — Apache **2.4.x** (x64), PHP **8.4.x Thread Safe (TS) x64** including matching `php8apache2_4.dll`, MariaDB **11.4.x** (x64), and phpMyAdmin **5.2.x**. Switching branches may require updating templates in `settings/`.
- **MariaDB cannot be downgraded:** the `mysql/data/` format is forward-only. Back up `mysql/data/` or create a SQL dump (`mariadb-dump`) before upgrading MariaDB.
- **VC++ runtime pairing:** newer Apache and PHP builds (e.g. VS17/VS18) may require matching or newer Visual C++ runtime DLLs. If a DLL load fails, update `vcruntime140.dll`, `vcruntime140_1.dll`, and `msvcp140.dll` in all three directories: `apache2\bin\`, `php\`, and `mysql\bin\`.
- **Troubleshooting:** check `logs/simplewamp.log`, `logs/apache-console.log`, `logs/mariadb-console.log`, `apache2/logs/error.log`, `apache2/logs/php_error.log`, and `mysql/data/mysql_error.log`, or run `SimpleWAMP.exe --selftest`.

### System tray

The tray icon keeps one consistent shape across all states (three solid bars on a transparent background) and communicates state through bar colour and hover tooltip: **green** (both servers running), **amber** (only one server running, or a running server is unresponsive), **red** (nothing running and at least one server failed or hit a port conflict), **cyan / blue / violet** matching the app icon (all stopped cleanly), and **blue** (starting or stopping). The context menu provides quick links, Start All / Stop All, **Show**, and **Exit**. Closing the window minimizes it to the tray by default while servers keep running. **Exit** attempts a graceful shutdown of both servers first. You can restore the window by double-clicking the tray icon or launching `SimpleWAMP.exe` again from the same folder. **Start minimized to tray** hides the window on startup as well.

### Themes, DPI and known limits

The theme can be Light, Dark, or follow Windows system app theme live. The launcher declares PerMonitorV2 DPI awareness and computes layout deterministically from a single scale factor without WinForms AutoScale heuristics (including live `WM_DPICHANGED` handling). For automated CI verification, scale can be overridden via the `SIMPLEWAMP_TEST_DPI=100|125|150|175|200` environment variable.

Spaces in the package path are fully supported. When placed in a path with non-ASCII characters (diacritics), the launcher first tries an ASCII 8.3 short path for PHP and then a directory junction in a writable ASCII location (`LocalAppData` or `ProgramData`, no administrator rights required when writable). The alias is used only for PHP configuration; Apache and MariaDB keep their original paths. If no alias is available, both servers still start with the original paths and the launcher displays a warning that extensions such as `mysqli` may fail to load; moving the package to an ASCII path resolves this (spaces remain fine).

<!-- AC9_RESULT --> AC-9: Verified working `mysqli` and SQL on `windows-latest` in a path with spaces, under `Public/Documents`, and in a path with diacritics via both ASCII junction and ASCII 8.3 alias. In the tested non-ASCII path without any alias, HTTP works, the launcher displays a warning, and `mysqli` does not load; CI run 47554897600 (commit 77e4c96; Apache 2.4.71, PHP 8.4.28, MariaDB 11.4.14), see CI artifact `ac9-path-result`.

Always extract into a writable folder. Config templates are read as UTF-8; if a template contains invalid UTF-8, the launcher reports the affected file and falls back to the Windows ANSI code page while still writing UTF-8 output.

The package ships without `settings/simplewamp.ini`. On first launch (including `--selftest`), the launcher creates it with defaults and picks Czech on Czech Windows UI or English otherwise. An existing `simplewamp.ini` always takes precedence and is never overwritten on startup. Do not copy an old MySQL `data/` directory into MariaDB; migrate databases via SQL export and import.

### Self-test

Run the headless self-test in PowerShell:

```powershell
$p = Start-Process .\SimpleWAMP.exe -ArgumentList '--selftest' -NoNewWindow -Wait -PassThru
$p.ExitCode
```

If you changed the MariaDB `root` password, set `SIMPLEWAMP_SELFTEST_PASSWORD` in the launcher environment instead of passing it on the command line. The self-test passes the password to the MariaDB client only via `MYSQL_PWD`.

Exit code `0` confirms both servers started, HTTP, PHP, and MariaDB login succeeded, both servers stopped gracefully, and no stray processes remain. Results are also recorded in `logs/simplewamp.log`.

## Build from source and tests

The launcher builds on both Linux and Windows with .NET SDK 10. The packaging script requires Python 3.12+ (standard library only). On Linux, the MariaDB datadir is initialized with the matching Linux build of the exact same MariaDB version; on Windows, the native MariaDB initializer runs without registering a Windows service.

```sh
dotnet build -c Release
dotnet test launcher/Tests -c Release --no-build
python3 tests/test_build.py -v
python3 build/build.py --launcher new             # dist/SimpleWAMP-…/ and dist/SimpleWAMP-….zip
```

The launcher output is `launcher/App/bin/Release/net48/SimpleWAMP.exe` (and `.exe.config`). The package uses standard binary names `apache2/bin/httpd.exe` and `mysql/bin/mariadbd.exe`. The build script verifies published SHA-256 checksums, PE DLL import closure, and VC++ runtime compatibility, and records versions and hashes in `BUILD-INFO.txt`. The optional local `tests/test_linux.py dist/<package-dir>` verifies the built package on Linux without running Windows binaries.

Linux CI builds the launcher and runs unit and build tests. The `windows-latest` workflow builds the native ZIP package, runs `--selftest`, verifies repeated MariaDB starts, forced launcher termination, two concurrent copies, non-ASCII path handling, and captures real-window UI screenshots across DPI 100–200 %, Light/Dark themes, and English/Czech.

## License

The launcher is licensed under GPL-3.0 (see `LICENSE`); bundled third-party components keep their own licenses and upstream sources in `THIRD-PARTY.md`.
