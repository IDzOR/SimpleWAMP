# HANDOFF – SimpleWAMP

Aktualizováno: 5. 12. 2026 (konec R2). Další relace: **koordinátor na výchozím Sonnetu 5.5** (rozhodnutí uživatele Q-5).

## Stav po R2 (5. 12. 2026) – HEAD `52c74c2` na `main` (+ commit s touto aktualizací)
- R2 (GUI, tray, motivy, DPI, ikony, i18n cs/en, odložené body z R1) schváleno reviewem (Opus 5.5, `reviewer-opus`) a **zelené ve Windows CI** (run 47539106028): AC-3/4/5/7/9/11, F-9, F-10, 7 příkazů tray, 36 screenshotů (en+cs, simulované DPI). AC-9: starý test v `Složka Čeština` potvrdil HTTP/PHP a přihlášení klientem MariaDB, **nikoli `mysqli`**; PHP log i ruční test potvrdily chybu načítání rozšíření. R3a přidává HTTP sondu, výsledek zatím čeká na Windows CI. AC-7 diagnostika aktivace okna z traye v logu CI.
- **Ručně zbývá uživateli:** AC-6 (hláška obsazeného portu v GUI) a AC-10 (skutečné DPI 100/150/200 %, motivy) podle `docs/MANUAL-CHECKLIST.md` (výsledkovou tabulku vložit zpět do chatu). Balík ke stažení = artefakt `SimpleWAMP-Windows` z posledního běhu Windows workflow na `main`.
- Testy: 73 unit, 13 build, test_linux 11/11 (nový i legacy).
- Trasy: reviewer běžel přes `reviewer-opus` (anthropic), protože Antigravity skupina Claude/GPT měla 5h okno na 0 % (`agy --print /usage`, ne Gemini skupina).
- **R3 (odloženo):** **Uložit – rozhodnutí uživatele R3, varianta A:** proti doslovnému F-6 restart pouze dotčeného běžícího serveru (Apache: port/kořen, MariaDB: port), původní SPEC beze změny, addendum píše koordinátor. Zbývá: kontrola volného portu před zastavením; ladné zastavení i při neošetřené výjimce (ThrowException→kill bez F-3); bílé okraje/šipky nativních prvků v tmavém režimu; testovatelná orchestrace `SaveAsync` do Core; vypnutí Windows při běžících serverech; M35 guard jazykového kódu; drobnosti checklistu (D-09 spuštění exe, D-10 umístění logu), D-14 zalomení popisku při 100 %, D-15 test počtu screenshotů; R-04, R-05, N-02, N-04.

## Stav po R1 (5. 12. 2026) – HEAD `c9586f6` na `main` = `origin/main`
- R1 hotov, schválen reviewem (Opus 5.5) a **prošel Windows CI** (`windows-latest`, run 47529117039): AC-3, AC-4, AC-5, AC-7, AC-11 a F-10 (špatné/prázdné heslo selže) ověřeny na skutečném Windows. Nová cesta: `launcher/{Core,App,Tests}`, `build/`, `.github/workflows/`.
- Rozhodnutí uživatele Q-R1-1 (D-8 × AC-11): balík je bez `settings/simplewamp.ini`; první start importuje `usbwebserver.ini`, jinak vytvoří výchozí.
- Nález z CI: Windows `mariadb-install-db.exe` nechává u root účtů alternativní `gssapi` a roli `PUBLIC` + DB `test` (libovolné heslo projde). `build.py` to po instalaci zabezpečí (R1a2); hesla `usbw`.
- Správa kola: `runs/R1/` (BRIEFy, ADDENDUM-1..3, reporty dev/tester/review) je mimo git a zůstává na disku.
- **Do R2 (odložené):** T2-02 `tests/test_linux.py` hledá `mariadb_linux` (nový režim `mariadb_linux-<digest>`); T2-01 cache `cacert.pem` při změně CA; T2-03/04 `{rootdir}`; ANSI šablony a neošetřené I/O při startu (T-02/T-03); test ANSI fallbacku legacy INI; N-01 diagnostika `mysql.user` bez sloupce alternativní autentizace; N-02 `PUBLIC` mazán přímo v tabulkách (jen 11.4.14); N-03 mutace hardeningu; R-12 scénář AC-7 po přidání „zavřít do trayi“ (CloseMainWindow); R-03 heslo v příkazové řádce samotestu.
- **R2 (GUI):** F-6, F-7, F-9, motivy a DPI, ikony; AC-6, AC-9, AC-10 + ruční checklist. Trasy beze změny; Antigravity Claude kvóta se resetuje cca 17:52 SEČ (reviewer buď `reviewer`, nebo `reviewer-opus`, zeptat se uživatele).

## Co je SimpleWAMP
Přenosný all-in-one vývojový balík Apache + PHP + MariaDB + phpMyAdmin pro Windows po vzoru
USBWebserveru 8.6 (2013, opuštěný). Má dvě části:
1. **Sestavovací skript balíku** (`build.py`): hotový a funkční. Uživatel balík ověřil na Windows („funguje vše parádně“).
2. **Nový spouštěč `SimpleWAMP.exe`** (C# WinForms, .NET Framework 4.8, x64, GPL-3.0): zatím neexistuje, má ho vyrobit round R1/R2 podle SPEC.

## Stav repozitáře (`/home/iggi/projects/SimpleWAMP`, git, větev `main`)
- Remote `origin` = https://github.com/IDzOR/SimpleWAMP (veřejné). Historie přepsána na autora `IDzOR <10334196+IDzOR@users.noreply.github.com>` (repo-local `user.name`/`user.email`) a pushnuta. Commit se SPEC: `3ea98c0`; HEAD = commit „HANDOFF: GitHub connected“ hned po něm (ověř `git log -1` a `git status`).
- `build.py`: stáhne oficiální buildy (ověří SHA-256), vybere minimální sadu souborů podle PE importů (`peimports.py`), vytáhne VC++ runtime z vc_redist (`cab.py`), inicializuje datadir MariaDB **linuxovým bintarem stejné verze**, vygeneruje šablony `settings/*`, ZIP s explicitními záznamy složek.
- `tests/test_linux.py`: smoke test balíku na serveru (11/11 PASS na posledním buildu).
- Aktuální balík: `dist/USBWebserver-modern-php8.4.28-mariadb11.4.14.zip` (+ kopie v `~/.hermes/attachments/`). Stále používá **původní** `usbwebserver.exe` a přejmenované binárky `httpd_usbwv8.exe` / `mysqld_usbwv8.exe`.
- Komponenty: Apache 2.4.71 VS18 x64, PHP 8.4.28 TS x64, MariaDB 11.4.14, phpMyAdmin 5.2.3, VC++ 14.52.
- `.cache/` a `dist/` jsou v `.gitignore`.

## SPEC
- `docs/SPEC-launcher-v1.md`, **SHA-256 `ff51f07868aba81ad8bb824c021b3802aaac957c139d32bf918efeb93361c39b`**, schválená uživatelem (Q-1 až Q-5 rozhodnuty, žádné `[Q-` nezbylo).
- SPEC neměnit. Konflikty řešit otázkou na uživatele nebo zapsat do addenda.

## Toolchain
- .NET SDK 10.0.404 v `~/.dotnet` (bez sudo). Spike: WinForms net48 x64 exe se na Linuxu sestaví (detail v SPEC D-11; spike v `~/.hermes/cache/scratch/spike-net48`, smazatelný).
- Na serveru jsou k dispozici PHP 8.4, apache2 a mariadb (systémové; pro datadir se ale **nesmí** použít systémová MariaDB 11.8, protože nejde downgradovat).
- Windows GUI tu není. Windows se ověřuje v CI `windows-latest` (až bude repo a token) a ručně u uživatele.

## GitHub (D-3d, SPEC kap. 9)
- **Připojeno 5. 12. 2026.** Fine-grained PAT jen pro `IDzOR/SimpleWAMP` (Contents RW, Workflows RW, Actions R) v `~/.config/simplewamp/github-token` (0600, 94 B). Repo-local credential helper ho čte ze souboru; v `.git/config` ani v historii token není (ověřeno grepem). Token nikdy nevypisovat, necommitovat, nepsat do chatu. Při volání API ho číst `$(tr -d '\r\n' < soubor)` a proměnnou hned `unset`.
- Ověřeno: push na `main` a čtení Actions API (0 běhů). CI workflow se napíše v R1 a ověří se po jeho push. Token má expiraci (uživatel volil při vytváření); HTTP 401 = požádat uživatele o nový token stejným postupem.

## Role a trasy (live `hermes delegation config --show` z 5. 12. 2026)
| Role | option | Model |
|---|---|---|
| Developer | `developer` (M) / `dev-heavy` (L: proces/Job Object/eventy) | openai-codex gpt-6.2-sol medium/high |
| Tester | `tester` | anthropic claude-sonnet-5-5 high |
| Reviewer | `reviewer` | antigravity-subscription-directsdk claude-opus-5-5 medium (reliability watch, logovat do `~/.hermes/delegation-reliability.md`) |

Pozor: koordinátor (Sonnet 5.5 na `anthropic`) sdílí model i předplatné s testerem. Testerovi dávat oracle ze SPEC, ne z dev reportu.

## Doporučené rozdělení
- **R1 (backend + CI):**
  - přesun skriptu do `build/`, repo layout podle SPEC kap. 6
  - `launcher/Core`, `launcher/Tests`, `launcher/App`: F-1 až F-5, F-8, F-10 a minimální okno
  - přepínač `build.py` pro nový spouštěč (standardní názvy binárek, D-6)
  - inicializace datadiru Windows buildem pro CI
  - workflows, `LICENSE` (GPL-3.0), `THIRD-PARTY.md`, `README.md`
  - AC-1 až AC-5, AC-7, AC-8, AC-11
- **R2 (GUI):** F-6, F-7, F-9, motivy a DPI, nové ikony. AC-6, AC-9, AC-10 + ruční checklist pro uživatele.

## Kroky další relace
1. `/home/iggi/.hermes/scripts/prework-disk-clean.sh`.
2. Ověřit trasy (`hermes delegation config --show`) a kvóty Codexu (`~/.local/state/agentsmon/usage/codex.json`).
3. Ověřit SHA-256 SPEC, HEAD a `git status` (čistý, `main` = `origin/main`).
4. Napsat `runs/R1/BRIEF-dev.md` (rozsah R1, AC, invarianty → testy) a dispatch `developer`/`dev-heavy`. Následně tester → reviewer podle skillu.
5. V každém reportu uživateli uvést model každého subagenta.

## Ověřená fakta pro implementaci
- MariaDB na Windows vytváří event `MySQLShutdown<PID>` (`sql/handle_connections_win.cc`, `create_shutdown_event()`, 11.4). `SetEvent` znamená ladné vypnutí bez hesla.
- Apache mpm_winnt: eventy `ap<PID rodiče>_shutdown` / `_restart` (`server/mpm/winnt/mpm_winnt.c`, `setup_signal_names`).
- Původní spouštěč (pro srovnání chování, NEKOPÍROVAT, D-4): VB6 zdroják 8.5 na `github.com/eltima-software/USB-Web-Server`, `Source - 8.5/`.
- Pasti z buildu balíku: viz skill `legacy-app-modernization-assessment`, `references/portable-wamp-stack.md`.
