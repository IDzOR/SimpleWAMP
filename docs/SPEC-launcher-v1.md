# SPEC – SimpleWAMP v1 (spouštěč)

Stav: **SCHVÁLENO uživatelem 5. 12. 2026** (otázky Q-1 až Q-5 rozhodnuté, viz konec).
Název projektu: **SimpleWAMP** (rozhodnutí uživatele Q-1). Exe: `SimpleWAMP.exe`.

## 1. Cíl

Napsat malý, jednoduchý all-in-one spouštěč přenosného vývojového WAMP balíku po vzoru
USBWebserveru 8.6. Zachovat to, co se na originálu uživateli líbí: jedno okno, start/stop,
tray, nic se neinstaluje, celý balík v jedné složce, malá velikost. Odstranit známé vady
originálu. Projekt bude open source na GitHubu.

## 2. Rozhodnutí uživatele (5. 12. 2026)

- **D-1** Jazyk a platforma: C# WinForms, **.NET Framework 4.8**, x64. Runtime je ve Windows 10 (1903+) a 11 předinstalovaný.
- **D-2** Vzhled: rozložení jako originál (levé menu Obecné / Nastavení / O programu, stavové řádky Apache a MySQL se semafory), osvěžená grafika, **světlý a tmavý režim**.
- **D-3** Vlastní název, zveřejnit jako open source na GitHubu.
- **D-3a** Název **SimpleWAMP** (rozhodnutí uživatele Q-1; na GitHubu 5. 12. 2026 žádné repo tohoto názvu).
- **D-3b** Licence spouštěče **GPL-3.0** (rozhodnutí uživatele Q-2). Přibalené komponenty mají své licence, vypíšou se v `THIRD-PARTY.md`.
- **D-3c** Výchozí porty **8080 / 3307** (rozhodnutí uživatele Q-4).
- **D-3d** GitHub: uživatel založí repo, token předá souborem na serveru (ne do chatu), CI na `windows-latest` (rozhodnutí uživatele Q-3). Viz kap. 9.
- **D-3e** Vývoj delegovaně podle `sdlc-delegation-workflow`: developer = Codex (`developer`), tester = Sonnet (`tester`), reviewer = Opus (`reviewer`); koordinátor = nová relace na výchozím Sonnetu podle `HANDOFF.md` (rozhodnutí uživatele Q-5).

## 3. Rozhodnutí koordinátora (nízký dopad, lze změnit)

- **D-4** Žádný kód, grafika ani překlady z originálu (Eltima: GPL pouze pro soukromé použití, komerční použití jen s jejich licencí; grafika patří Border-IT). Chování se implementuje nově podle popisu v této SPEC. Ikony a grafika budou nové (SVG → ICO/PNG generované při buildu).
- **D-5** Struktura balíku zůstane jako u USBWebserveru, aby fungoval stávající `build.py`: `apache2/ php/ mysql/ phpmyadmin/ root/ settings/ lang/ tmp/`.
- **D-6** Binárky se vrátí k původním názvům (`httpd.exe`, `mariadbd.exe`). Spouštěč hlídá procesy podle PID, ne podle jména. `build.py` dostane přepínač pro nový spouštěč.
- **D-7** Šablony v `settings/` a zástupné značky zůstávají kompatibilní: `{path}`, `{port}`, `{rootdir}`, `{mysqlport}`. Výstupní konfigurace se zapisují v UTF-8 bez BOM. Do `{path}` jde cesta s dopřednými lomítky.
- **D-8** Vlastní soubor nastavení `settings/simplewamp.ini`. Pokud chybí a existuje `settings/usbwebserver.ini`, převezmou se z něj porty, root a volby (jednorázový import).
- **D-9** Jazyky ve v1: čeština a angličtina. Vlastní formát `lang/<kód>.ini` (UTF-8), další jazyky lze doplnit bez překladu programu.
- **D-10** Architektura:
  - `Core` (netstandard2.0, bez závislostí na Windows): šablony, ini, i18n, rotace logů, model stavu. Unit testy (net10.0) běží i na Linuxu.
  - `App` (net48 WinForms): GUI, procesy, Job Object, tray, porty.
- **D-11** Build jedním příkazem `dotnet build` (SDK-style csproj, `Microsoft.NETFramework.ReferenceAssemblies`, `EnableWindowsTargeting=true`, `<Reference Include="System.Windows.Forms" />` místo `UseWindowsForms`), na Linuxu i na Windows. Výstupem je jedno exe + `.exe.config`.
  **Ověřeno spikem 5. 12. 2026:** .NET SDK 10.0.404 v `~/.dotnet` (instalace `dotnet-install.sh --channel LTS`, bez sudo) sestavil na Linuxu WinForms net48 x64 exe (`PE32+ … x86-64 Mono/.Net assembly`, 5 kB) bez chyb a varování.

## 4. Rozsah v1 – funkce

### F-1 Spuštění
- Při startu se z šablon `settings/httpd.conf`, `settings/my.ini` a `settings/php.ini` vygenerují `apache2/conf/httpd.conf`, `mysql/my.ini` a `php/php.ini` (dosazení D-7).
- Pokud je zapnutá volba „spustit servery automaticky“ (výchozí ano), spustí se Apache a MariaDB.
- Volitelně se otevře prohlížeč na `http://localhost:{port}/` (volba, výchozí ne).

### F-2 Procesy
- Apache: `apache2/bin/httpd.exe`, MariaDB: `mysql/bin/mariadbd.exe --defaults-file="…/mysql/my.ini"`. Okno konzole se nezobrazuje.
- Všechny potomky drží **Job Object** s `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`: když spouštěč spadne nebo ho někdo zabije, servery skončí s ním.
- Stav se sleduje přes handle vlastního procesu (konec procesu) a TCP sondu na port. Zelená = proces běží a port přijímá spojení, žlutá = startuje nebo se zastavuje, červená = neběží.

### F-3 Ladné zastavení
- **MariaDB:** signál pojmenovaného eventu `MySQLShutdown<PID>`, který mariadbd na Windows vytváří (ověřeno ve zdrojácích: `sql/handle_connections_win.cc`, `create_shutdown_event()`, MariaDB 11.4). Pak čekat až 30 s, teprve potom kill (v logu spouštěče je to vidět). Nepotřebuje heslo root.
- **Apache:** signál eventu `ap<PID>_shutdown` (ověřeno: `server/mpm/winnt/mpm_winnt.c`, `setup_signal_names("ap%lu")`, PID rodičovského procesu). Čekat až 15 s, pak kill.
- **Restart Apache** (např. po změně nastavení) přes `ap<PID>_restart`.
- Tlačítko Stop i zavření okna nebo menu Ukončit použijí ladné zastavení.

### F-4 Kontrola portů
- Před startem ověřit, že port Apache i MariaDB na 127.0.0.1 je volný.
- Pokud je obsazený, zjistit PID a název procesu (`GetExtendedTcpTable`) a ukázat hlášku typu „Port 8080 používá skype.exe (PID 1234). Změňte port v Nastavení.“ Server se nespustí.

### F-5 Jedna instance na složku
- Mutex pojmenovaný podle hashe cesty ke složce. Druhé spuštění ze stejné složky jen vyvolá okno první instance.
- Dvě kopie v různých složkách smí běžet současně, pokud mají různé porty.

### F-6 Okno (D-2)
- **Obecné:** dva řádky (Apache, MySQL) se semaforem, stavem a tlačítkem Start/Stop. Dále tlačítka: Otevřít localhost, phpMyAdmin, Složka root, Logy.
- **Nastavení:** port Apache, port MySQL, root složka (výběr složky; uvnitř balíku se ukládá relativně jako `{path}/…`), jazyk, motiv (systém / světlý / tmavý), otevřít prohlížeč po startu, spouštět minimalizovaně do trayi, spouštět servery automaticky. Uložení přegeneruje konfigurace a restartuje servery, které běží.
- **O programu:** verze spouštěče, verze komponent (z `BUILD-INFO.txt`, jinak z exe), odkaz na GitHub, licence.
- Velikost okna podobná originálu, správné škálování na 100–200 % DPI (PerMonitorV2).
- **Tmavý režim:** podle systému (`AppsUseLightTheme`) nebo podle nastavení. Tmavý titulní pruh přes `DWMWA_USE_IMMERSIVE_DARK_MODE`.

### F-7 Tray
- Ikona ve třech stavech (vše běží / něco neběží / přechod).
- Menu: Otevřít localhost, phpMyAdmin, Složka root, Start vše, Stop vše, Zobrazit, Ukončit.
- Zavření okna křížkem minimalizuje do trayi, pokud je zapnutá volba „zavřít do trayi“ (výchozí ano). Ukončit = F-3.

### F-8 Logy
- Logy se při startu **nemažou**. Soubor větší než 10 MB se před startem přejmenuje na `.1` (drží se jedna starší kopie).
- Menu Logy otevře ve výchozím editoru: Apache error log, access log, PHP error log, MariaDB error log a vlastní log spouštěče `logs/simplewamp.log`.

### F-9 Cesty
- Funguje z cesty s mezerami.
- **Diakritika v cestě:** spouštěč sám je plně Unicode. Pokud některá komponenta s takovou cestou selže, ukáže se srozumitelná hláška. Skutečné chování komponent ověří test na Windows (AC-9).

### F-10 Samotest
- `<exe> --selftest` bez GUI:
  1. vygeneruje konfigurace a spustí oba servery,
  2. ověří HTTP 200 na `/` a PHP (vrácená verze),
  3. přihlásí se do DB přes `mysql/bin/mariadb.exe` (root/heslo z parametru),
  4. ladně zastaví oba servery.
- Kontroluje, že v MariaDB logu je „Shutdown complete“ a že nezůstal žádný proces.
- Exit kód 0/1, výstup do konzole i do logu. Slouží pro CI na Windows.

## 5. Mimo rozsah v1

Virtuální hosty, přepínání verzí PHP, aktualizace komponent ze spouštěče, služba Windows,
HTTPS, autostart s Windows, další databáze, editor konfigurací v GUI.

## 6. Repozitář

```
launcher/Core/            netstandard2.0
launcher/App/             net48 WinForms
launcher/Tests/           net10.0 unit testy Core
build/build.py            sestavení balíku (stávající skript, + přepínač pro nový spouštěč)
build/templates/
tests/test_linux.py       stávající smoke test
.github/workflows/        CI: build + unit testy (Linux), build balíku + --selftest (windows-latest)
LICENSE, THIRD-PARTY.md, README.md
```

## 7. Akceptační kritéria

- **AC-1** `dotnet build -c Release` projde na Linuxu. Výstupem je x64 exe pro net48 s velikostí ≤ 1 MB (bez grafiky v resources ≤ 500 kB).
- **AC-2** Unit testy Core (šablony, import usbwebserver.ini, ini/i18n, rotace logů) projdou na Linuxu.
- **AC-3** Na Windows (CI `windows-latest` a ruční test uživatele) `--selftest` nad balíkem z `build.py` vrátí 0.
- **AC-4** Po ladném zastavení MariaDB další start neprovádí crash recovery (v error logu není „Starting crash recovery“).
- **AC-5** Zabití spouštěče přes Správce úloh ukončí i httpd.exe a mariadbd.exe (Job Object).
- **AC-6** Obsazený port: server se nespustí a hláška obsahuje název a PID procesu, který port drží.
- **AC-7** Druhé spuštění ze stejné složky nevytvoří druhou instanci. Dvě kopie v různých složkách s různými porty běží současně a navzájem si procesy nezastavují.
- **AC-8** Logy se při startu nemažou. Rotace při > 10 MB.
- **AC-9** Balík spuštěný z cesty s mezerami funguje. Z cesty s diakritikou buď funguje, nebo zobrazí jasnou hlášku, výsledek se zapíše do README.
- **AC-10** Světlý i tmavý motiv, čitelné při 100 %, 150 % a 200 % DPI (screenshoty z ručního testu).
- **AC-11** Import nastavení z `settings/usbwebserver.ini` při prvním spuštění.

## 8. Ověřování a jeho limity

- Koordinátor ani vývojáři nemají Windows s GUI.
- CI na `windows-latest` ověří AC-3, AC-4, AC-5 a AC-7 neinteraktivně (samotest + skriptované scénáře).
- GUI (AC-6 hláška, AC-10) ověří uživatel ručně podle checklistu.

## 9. GitHub a CI

- Repo `SimpleWAMP` zakládá uživatel. Token = fine-grained PAT jen pro toto repo: Contents RW, Workflows RW, Actions R, Metadata R.
- Token se **nepíše do chatu**. Uživatel ho uloží přes SSH: `mkdir -p ~/.config/simplewamp && install -m 600 /dev/stdin ~/.config/simplewamp/github-token` (vložit, Enter, Ctrl+D). Agent ho čte jen jako credential helper, nikdy ho nevypisuje ani necommituje.
- Workflow 1 (ubuntu): `dotnet build` + unit testy. Workflow 2 (windows-latest): `build.py` vyrobí balík (s cache stažených komponent), spustí `SimpleWAMP.exe --selftest` a skriptované scénáře AC-4, AC-5, AC-7; artefakty = balík ZIP + logy.
- Build balíku na Windows runneru: datadir MariaDB lze inicializovat přímo Windows buildem (`mariadb-install-db.exe`); Linuxová cesta zůstává pro build na serveru.

## Rozhodnuté otázky

| ID | Otázka | Rozhodnutí |
|---|---|---|
| Q-1 | Název projektu | rozhodnutí uživatele Q-1: **SimpleWAMP** |
| Q-2 | Licence spouštěče | rozhodnutí uživatele Q-2: **GPL-3.0** |
| Q-3 | GitHub a CI na Windows | rozhodnutí uživatele Q-3: uživatel založí repo a dá token; CI `windows-latest` |
| Q-4 | Výchozí porty | rozhodnutí uživatele Q-4: **8080 / 3307** |
| Q-5 | Postup vývoje | rozhodnutí uživatele Q-5: delegovaně (dev Codex, tester Sonnet, reviewer Opus), koordinátor nová relace na Sonnetu podle HANDOFF |
