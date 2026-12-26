# SimpleWAMP — User & Technical Guide

**English** · [Čeština](GUIDE.cs.md)

Portable local WAMP environment for Windows 10 (1903+) and Windows 11 x64: Apache, PHP, MariaDB, phpMyAdmin, and a native WinForms launcher on .NET Framework 4.8. No installation required.

## Running on Windows

1. Extract the full ZIP archive into a writable folder and launch `SimpleWAMP.exe`.
2. Web runs at <http://localhost:8080/> and phpMyAdmin at <http://localhost:8080/phpmyadmin/>. Database: `127.0.0.1:3307`, user `root`, initial password `simplew`. By default both servers listen only on loopback. Do not expose the stack to the network with the default password; it is intended for local development, not production.
3. In **Overview** (left icon rail; two non-interactive status icons at the bottom of the rail show the state of Apache and MariaDB) you can start and stop each server independently. A green badge means running, amber means transitioning, unresponsive, or a port conflict (with a **Change port** button right inside the card), and grey means stopped. From Overview you can also open localhost, phpMyAdmin, the web root folder, and **Logs**. Both Apache and MariaDB have a manual restart button (visible only while running without a port conflict; restarts only that server; restarting from Overview shows no bottom status message — progress is shown by the **Restarting…** pill on the card and the blue rail icon). Log files larger than 10 MiB are rotated to `.1` before start.

The package contains `SimpleWAMP.exe`, `LICENSE`, `README.txt`, and four directories: `root/` for sites, `data/mysql/` for databases, `components/` for Apache, PHP, MariaDB and phpMyAdmin, and `app/` for settings and languages (`app/settings/`), logs (`app/logs/`), documentation (`app/docs/`), and temporary files (`app/tmp/`). Extract into a fresh folder instead of overwriting an older package.
`app/docs/` contains the English and Czech guides, `CHANGELOG.md`, `THIRD-PARTY.md`, and `BUILD-INFO.txt`.

### Settings

In **Settings** you can change ports, the web root, language, theme, and startup or close behaviour. A port must be distinct from the other service's port and in the range 1–65535. Click the check mark next to the field or press **Enter** to save even an occupied port. Without confirmation, leaving the field discards the draft and restores the saved port. An invalid draft shows an error and briefly reports the revert on leaving. A typed, occupied port has an amber outline and a message identifying the listener when known. Once confirmed, **Applied** appears briefly; if the saved port is still occupied, only the amber outline remains. Saving a port restarts the corresponding service if it was running; if its new port is occupied, it stays stopped and **Overview** shows a port conflict. A stopped service is not started. Changing the MariaDB port also gracefully reloads a running Apache so PHP picks up the new `mysqli.default_port`.

The web root still applies on **Enter** or on leaving the field. Choose an existing directory other than the package folder, its ancestors, or `data/`, `components/`, `app/` or their subdirectories. Selecting a valid folder within the package saves a relative path (e.g. `root_directory={path}/root`), so the package stays movable. A web-root change reloads Apache while it is running; language, theme and startup or tray options apply immediately without restarting servers. Settings update `app/settings/simplewamp.ini` and regenerate runtime configs. For manual edits, change templates under `app/settings/`, not generated component files.

Drag the window with the left mouse button from any non-interactive area, including cards and text. Inputs, buttons, switches, dropdowns and links keep their normal behaviour.

### PHP versions

The **PHP versions** page (the arrow in the left rail) shows all offered branches. A filled tile is in use, a tile with a check mark is downloaded and a dashed one can be downloaded. Clicking a tile only selects it; the actions are on the buttons below.

- **Download** is the only place where SimpleWAMP connects to the internet. It reads the package list from GitHub, downloads the selected branch, verifies its SHA-256 and stores it in its own folder, for example `components/php-8.6`. The version is not used until you click **Use**.
- **Use** switches all sites at once and restarts only Apache; requests still running are ended after a few seconds. If Apache does not start with the new version, the previous one is restored.
- **Delete** removes the folder of that version. Sites and databases are kept. The version in use cannot be deleted.
- PHP 8.2 and older no longer receive security fixes. Use them only to test old sites. A version whose support ends moves among the unsupported ones by itself. The first of PHP 5.6 to 7.1 also downloads phpMyAdmin 4.9, because the current one does not support them.
- **Show PHP errors** decides whether errors and warnings are printed into the page. Turn it off when an old site prints warnings; it also hides serious errors, so a broken site may show an empty page. Everything stays in the PHP log. A site can turn the output on by itself. It restarts only Apache.
- **MariaDB strict mode** rejects inexact data. Turn it off (an empty `sql_mode`) when an old site stores, for example, an empty text in a number column. It restarts only MariaDB and applies to all databases.

One `app/settings/php.ini` serves all versions. Extensions that a version does not have are skipped.

**Your own PHP:** extract an archive from [windows.php.net](https://windows.php.net/download/) into a folder with any name in `components/`. It must be the **x64 Thread Safe** build. The launcher recognizes PHP by its files, not by the folder name, and creates the Apache settings it needs in `app/tmp/php`; the archive stays unchanged. Unsuitable or incomplete builds are marked with the reason. Of two folders with the same branch, the newer one is used. PHP 5 from php.net also needs `msvcr110.dll` from Visual C++ 2012 x64.

### Component packages

Ready-made packages of supported branches are in [SimpleWAMP-components](https://github.com/IDzOR/SimpleWAMP-components/releases). Stop both servers, delete the old component folder (for example `components/apache2`), extract the ZIP into the folder with `SimpleWAMP.exe` and start the servers. Sites, databases and settings are kept. PHP versions are easiest to add on the **PHP versions** page. The rest of this chapter applies only to upstream archives.

### Manual component swap

Versions shown in **About** are read directly from the actual files (`httpd.exe`, `php.exe`, `mariadbd.exe`, `components/phpmyadmin/RELEASE-DATE-*` or `Version.php`/`package.json`, `vcruntime140.dll`); `app/docs/BUILD-INFO.txt` is only a fallback. On startup the launcher verifies the required package files (`components/apache2/bin/httpd.exe`, a usable PHP in any folder of `components/`, `components/mysql/bin/mariadbd.exe`, `components/phpmyadmin/index.php`, `data/mysql/mysql/`) and reports any missing parts clearly.

- **What to replace:** stop both servers and exit SimpleWAMP. Replace only the component directory (`components/apache2/`, the PHP folder, `components/mysql/`, or `components/phpmyadmin/`). For Apache, PHP and MariaDB, keep or replace the matching VC++ DLLs as described below.
- **Apache:** copy the contents of the upstream `Apache24/` directory directly into `components/apache2/`, not the `Apache24/` directory itself.
- **PHP:** extract the archive into a new folder in `components/`, see **PHP versions** above. The HTTPS certificates are shared in `app/settings/cacert.pem`.
- **MariaDB:** replace `components/mysql/` without touching `data/`.
- **Template paths not supplied by the upstream archives:**
  <!-- TEMPLATE_PATHS --> Your databases live in `data/mysql`.
  <!-- TEMPLATE_PATHS --> At runtime the services use or create `app/tmp`, `app/tmp/httpd.pid`, `app/logs/error.log`, `app/logs/access.log`, `app/logs/php_error.log` and `data/mysql/mysql_error.log`. Do not copy these from old component folders.
  Your own settings select the web root and any `cgi-bin` directory beneath it; neither comes from a component archive.
- **Never overwrite:** leave `root/` (sites), `data/` (databases in `data/mysql/`) and `app/` (settings, logs and documentation) untouched. phpMyAdmin settings live in `app/settings/phpmyadmin.php`; when replacing phpMyAdmin, only copy the small `components/phpmyadmin/config.inc.php` that points to them. The launcher recreates `app/tmp/phpmyadmin/` if it is missing.
- **Branch compatibility:** supported branches are Apache **2.4.x** (x64), PHP **5.6 to 8.6 Thread Safe (TS) x64**, MariaDB **11.4.x** (x64), and phpMyAdmin **5.2.x** (**4.9.x** for PHP 5.6 to 7.1). Other branches may require updating templates in `app/settings/`.
- **Missing system tables:** if `data/mysql/mysql/` is missing, the launcher and Apache can still run, but MariaDB cannot. Exit SimpleWAMP and restore `data/mysql/` from a backup. If you have no databases to recover, extract a fresh package into a separate folder. The launcher does not initialize an empty database.
- **MariaDB cannot be downgraded:** the `data/mysql/` format is forward-only. Back up `data/mysql/` or create a SQL dump (`mariadb-dump`) before upgrading MariaDB.
- **VC++ runtime pairing:** newer Apache and PHP builds (e.g. VS17/VS18) may require matching or newer Visual C++ runtime DLLs. If a DLL load fails, update `vcruntime140.dll`, `vcruntime140_1.dll`, and `msvcp140.dll` in all three directories: `components\apache2\bin\`, the PHP folder (for example `components\php-8.4\`), and `components\mysql\bin\`.
- **Troubleshooting:** check `app/logs/simplewamp.log`, `app/logs/apache-console.log`, `app/logs/mariadb-console.log`, `app/logs/error.log`, `app/logs/access.log`, `app/logs/php_error.log`, and `data/mysql/mysql_error.log`, or run `SimpleWAMP.exe --selftest`.

### System tray

The tray icon keeps one consistent shape across all states (three solid bars on a transparent background) and communicates state through bar colour and hover tooltip: **green** (both servers running), **amber** (only one server running, or a running server is unresponsive), **red** (nothing running and at least one server failed or hit a port conflict), **cyan / blue / violet** matching the app icon (all stopped cleanly), and **blue** (starting or stopping). The context menu provides quick links, Start All / Stop All, **Show**, and **Exit**. Closing the window minimizes it to the tray by default while servers keep running. **Exit** attempts a graceful shutdown of both servers first. You can restore the window by double-clicking the tray icon or launching `SimpleWAMP.exe` again from the same folder. Under **Settings → Behaviour**, **Start in the system tray** starts with the window hidden, **Minimize to the system tray** sends the title-bar Minimize button to the tray instead of the taskbar (off by default), and **Close to the system tray** controls what the close button does. The three switches are independent and apply immediately without restarting a server.

### Themes, DPI and known limits

The theme can be Light, Dark, or follow Windows system app theme live. The launcher declares PerMonitorV2 DPI awareness and computes layout deterministically from a single scale factor without WinForms AutoScale heuristics (including live `WM_DPICHANGED` handling). For automated CI verification, scale can be overridden via the `SIMPLEWAMP_TEST_DPI=100|125|150|175|200` environment variable.

Spaces in the package path are fully supported. When placed in a path with non-ASCII characters (diacritics), the launcher first tries an ASCII 8.3 short path for PHP and then a directory junction in a writable ASCII location (`LocalAppData` or `ProgramData`, no administrator rights required when writable). The alias is used only for PHP configuration; Apache and MariaDB keep their original paths. If no alias is available, both servers still start with the original paths and the launcher displays a warning that extensions such as `mysqli` may fail to load; moving the package to an ASCII path resolves this (spaces remain fine). Keep the full path to the extracted package folder at about 130 characters or less. The longest bundled relative path is about 127 characters, and some Windows extraction tools still enforce `MAX_PATH`.

<!-- PATH_COMPATIBILITY_RESULT --> Windows CI tests `mysqli` and a SQL query in paths with spaces and in paths with diacritics using an ASCII junction or, when supported by the runner, an ASCII 8.3 alias. A separate check verifies that HTTP still works and the launcher warns when no ASCII alias is available.

Always extract into a writable folder. Config templates are read as UTF-8; if a template contains invalid UTF-8, the launcher reports the affected file and falls back to the Windows ANSI code page while still writing UTF-8 output.

The package ships without `app/settings/simplewamp.ini`. On first launch (including `--selftest`), the launcher creates it with defaults and picks Czech on Czech Windows UI or English otherwise. If `simplewamp.ini` already exists, the launcher reads it and leaves it unchanged unless it needs to replace an invalid web root. Do not copy an old MySQL data directory into `data/mysql/`; migrate databases via SQL export and import.

### Self-test

Run the headless self-test in PowerShell:

```powershell
$p = Start-Process .\SimpleWAMP.exe -ArgumentList '--selftest' -NoNewWindow -Wait -PassThru
$p.ExitCode
```

If you changed the MariaDB `root` password, set `SIMPLEWAMP_SELFTEST_PASSWORD` in the launcher environment instead of passing it on the command line. The self-test passes the password to the MariaDB client only via `MYSQL_PWD`.

Exit code `0` confirms both servers started, HTTP, PHP, and MariaDB login succeeded, both servers stopped gracefully, and no stray processes remain. Results are also recorded in `app/logs/simplewamp.log`. If the MariaDB system tables are missing, the self-test reports the missing component and returns `1` without starting either server.

## Building and versions

The launcher builds on both Linux and Windows with .NET SDK 10. The packaging script requires Python 3.12+ (standard library only). On Linux, the MariaDB datadir is initialized with the matching Linux build of the exact same MariaDB version; on Windows, the native MariaDB initializer runs without registering a Windows service.

```sh
dotnet build -c Release
dotnet test launcher/Tests -c Release --no-build
python3 tests/test_build.py -v
python3 build/build.py             # dist/SimpleWAMP-…/ and dist/SimpleWAMP-….zip
```

The launcher output is `launcher/App/bin/Release/net48/SimpleWAMP.exe`. The packaging script builds the launcher and verifies its version against `VERSION`, the single version source. The archive is `SimpleWAMP-X.Y.Z.zip` and its root is `SimpleWAMP-X.Y.Z`. `app/docs/BUILD-INFO.txt` records `Build commit: <sha7>`, `Version: X.Y.Z`, and component versions and hashes. Use `--build-commit <seven lowercase hex characters>` to set the revision, or omit it to use the first seven characters of Git HEAD. **About** shows `SimpleWAMP  vX.Y.Z`; the startup log uses `SimpleWAMP X.Y.Z`. The EXE stores `X.Y.Z.0` as its fixed numeric file version and `X.Y.Z` in both the `FileVersion` and `ProductVersion` strings. The script verifies published SHA-256 checksums, PE DLL import closure, VC++ runtime compatibility and package layout. The distributable omits the development sidecar `SimpleWAMP.exe.config`. Run `tests/test_linux.py dist/<package-dir>` to verify the package on Linux without launching Windows binaries.

Each delivered package needs a new `MAJOR.MINOR.PATCH` version: PATCH for a fix or small change, MINOR for a new feature, MAJOR for an incompatible change. Update `VERSION` and `CHANGELOG.md` in one commit. Once CI passes, create the annotated tag `vX.Y.Z` on that commit. Publishing the tag triggers the release workflow, which checks that the tag matches `VERSION` and builds a draft pre-release.

Linux CI builds the launcher and tests the package layout with a fixture. The `windows-latest` workflow builds the native ZIP package, checks the extracted layout, runs `--selftest`, verifies repeated MariaDB starts, forced launcher termination, two concurrent copies, non-ASCII path handling, and captures real-window UI screenshots across DPI 100–200 %, Light/Dark themes, and English/Czech.

## License

The launcher is licensed under GPL-3.0 (see `LICENSE`); bundled third-party components keep their own licenses and upstream sources in `app/docs/THIRD-PARTY.md`.
