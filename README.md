<p align="center"><img src="assets/logo.svg" width="96" alt="SimpleWAMP"></p>

<h1 align="center">SimpleWAMP</h1>
<p align="center">
  Fast, ultra-lightweight, truly portable local WAMP environment for Windows 10 (1903+) &amp; Windows 11 (x64)<br>
  <sub>Apache 2.4 · PHP 8.4 · MariaDB 11.4 · phpMyAdmin 5.2 · GPL-3.0 · no installer, no ads, no telemetry</sub>
</p>

<p align="center"><b>English</b> · <a href="README.cs.md">Čeština</a></p>
<p align="center"><sub>The launcher interface speaks English and Czech (auto-detected from Windows).</sub></p>

---

<p align="center">
  <img src="assets/screenshots/overview-dark.png" width="48%" alt="Overview — dark theme">
  <img src="assets/screenshots/overview-light.png" width="48%" alt="Overview — light theme">
</p>
<p align="center">
  <img src="assets/screenshots/settings-dark.png" width="48%" alt="Settings">
  <img src="assets/screenshots/about-dark.png" width="48%" alt="About">
</p>

SimpleWAMP bundles a modern 64-bit **Apache + PHP + MariaDB + phpMyAdmin** stack with a native WinForms launcher (~360 KB) in a single **~39 MB** portable archive. No installer, no Windows services, no registry entries, no heavy Electron shell — extract to any folder (even a USB stick) and run.

## Why SimpleWAMP?

- **Truly portable, zero clutter** — extract and launch. Everything stays inside one folder, including app-local Visual C++ runtime DLLs and relative web-root paths. Delete the folder to uninstall.
- **Tiny & instant native launcher** — written in C# WinForms on .NET Framework 4.8 (already built into Windows 10 & 11). Starts immediately with minimal RAM and CPU overhead.
- **Flexible tray behaviour** — choose independently whether SimpleWAMP starts, minimizes, or closes to the system tray; Minimize uses the taskbar by default.
- **Modern Windows 10/11 UI** — clean icon rail with live service indicators, Light / Dark / System themes, crisp Per-Monitor V2 DPI scaling (100–200 %), compact fixed window, and full system tray integration.
- **Zero-friction settings** — no Save button needed. Confirm ports with the check mark or **Enter**; leaving the field without confirming restores the saved port. Other settings apply automatically, and invalid inputs revert cleanly.
- **Smart port-conflict detection** — if another program holds port `8080` or `3307`, SimpleWAMP identifies the process and PID and jumps straight to the port field in one click.
- **Spaces & diacritics ready** — works out of the box in folders with spaces and handles non-ASCII paths automatically for PHP extensions.
- **Safe & private by default** — Apache and MariaDB bind exclusively to loopback (`127.0.0.1`), shut down gracefully on exit, and never phone home.
- **Transparent & easy to maintain** — clean config templates in `app/settings/`, one-click access to all logs, live version inspection directly from binaries, and straightforward manual component swaps.

## What's inside

| Component | Branch / Target | Notes |
|---|---|---|
| **SimpleWAMP Launcher** | .NET Framework 4.8 (x64) | Native WinForms GUI, ~360 KB, GPL-3.0 |
| **Apache HTTP Server** | 2.4.x (VS18 x64) | Apache Lounge Win64 build, `mod_rewrite`, `headers`, `expires`, `deflate` |
| **PHP** | 8.4.x Thread Safe (x64) | 17 extensions pre-enabled: `curl`, `exif`, `fileinfo`, `gd`, `mbstring`, `mysqli`, `openssl`, `pdo_mysql`, `pdo_pgsql`, `pdo_sqlite`, `pgsql`, `soap`, `sockets`, `sodium`, `sqlite3`, `tidy`, `zip` |
| **MariaDB** | 11.4.x (x64) | Pre-initialized `utf8mb4` datadir, loopback-only |
| **phpMyAdmin** | 5.2.x | Ready at `/phpmyadmin/` |
| **VC++ Runtime** | App-local DLLs | Bundled next to binaries — no separate redistributable needed |

## Quick start

**Requirements:** Windows 10 (version 1903 or newer) or Windows 11, 64-bit (x64). No extra runtime installation needed (.NET Framework 4.8 is built into Windows; Visual C++ runtime DLLs are bundled).

1. Download the package ZIP and extract it to a writable folder.
2. Run `SimpleWAMP.exe`.
3. Open your browser:
   - **Local web:** `http://localhost:8080/` (files live in `root\`)
   - **phpMyAdmin:** `http://localhost:8080/phpmyadmin/`
   - **MariaDB:** `127.0.0.1:3307` — user `root`, initial password `simplew`

> For local development only. Change the initial `root` password before storing real data, and do not expose the stack to untrusted networks.

## Package structure

```text
SimpleWAMP-…/
├── SimpleWAMP.exe
├── LICENSE
├── README.txt
├── data/
│   └── mysql/
├── root/
├── components/
│   ├── apache2/
│   ├── php/
│   ├── mysql/
│   └── phpmyadmin/
└── app/
    ├── settings/
    │   └── lang/
    ├── logs/
    ├── docs/
    │   ├── GUIDE.md
    │   ├── GUIDE.cs.md
    │   ├── THIRD-PARTY.md
    │   └── BUILD-INFO.txt
    └── tmp/
```

Put sites in `root/`. Launcher settings and templates are in `app/settings/`; logs are in `app/logs/` except MariaDB’s `mysql_error.log`, which is in `data/mysql/` with the databases.

## Documentation

Full technical documentation — settings, manual component swapping, tray icons, troubleshooting, `--selftest`, and building from source:

- **[User & Technical Guide (English)](docs/GUIDE.md)**
- **[Uživatelský a technický návod (Čeština)](docs/GUIDE.cs.md)**

## Privacy

SimpleWAMP has **no telemetry, no analytics, no accounts, and no background network requests**. Both servers listen only on `127.0.0.1` by default.

## License

The SimpleWAMP launcher is licensed under **[GPL-3.0](LICENSE)**. Bundled third-party components keep their own licenses and upstream source links — see **[THIRD-PARTY.md](THIRD-PARTY.md)**.

© 2026 IDžOR
