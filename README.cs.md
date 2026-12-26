<p align="center"><img src="assets/logo.svg" width="96" alt="SimpleWAMP"></p>

<h1 align="center">SimpleWAMP</h1>
<p align="center">
  Rychlé, ultralehké a skutečně přenosné lokální WAMP prostředí pro Windows 10 (1903+) a Windows 11 (x64)<br>
  <sub>Apache 2.4 · PHP 5.6–8.6 · MariaDB 11.4 · phpMyAdmin 5.2 · GPL-3.0 · bez instalace, bez reklam, bez telemetrie</sub>
</p>

<p align="center"><a href="README.md">English</a> · <b>Čeština</b></p>
<p align="center"><sub>Rozhraní spouštěče mluví česky a anglicky (podle jazyka Windows).</sub></p>

---

<p align="center">
  <img src="assets/screenshots/overview-dark-cs.png" width="48%" alt="Přehled — tmavý motiv">
  <img src="assets/screenshots/overview-light-cs.png" width="48%" alt="Přehled — světlý motiv">
</p>
<p align="center">
  <img src="assets/screenshots/php-dark-cs.png" width="48%" alt="Verze PHP">
  <img src="assets/screenshots/settings-dark-cs.png" width="48%" alt="Nastavení">
</p>

SimpleWAMP spojuje moderní 64bitový balík **Apache + PHP + MariaDB + phpMyAdmin** s nativním spouštěčem WinForms (~400 KB) do jediného přenosného archivu o velikosti **~39 MB**. Žádný instalátor, žádné služby Windows, žádný zápis do registrů, žádný těžkopádný Electron — stačí rozbalit kamkoli (klidně na flash disk) a spustit.

## Proč SimpleWAMP?

- **Přepínání verzí PHP** — PHP 8.4 je přibalené, další větve od 5.6 po 8.6 stáhnete a přepnete na jedné stránce. Restartuje se jen Apache, a když s novou verzí nenaběhne, vrátí se předchozí.
- **Pomoc se starými weby** — jedním přepínačem skryjete chyby PHP ze stránek (v logu zůstanou), druhým povolíte databázi nepřesná data.
- **Skutečně přenosný, bez nepořádku v systému** — rozbalíte a jedete. Vše zůstává v jedné složce včetně přibaleného Visual C++ runtime a relativních cest ke kořenu webu. Odinstalace = smazání složky.
- **Drobný a bleskurychlý nativní spouštěč** — C# WinForms nad .NET Framework 4.8 (součást Windows 10 a 11). Okamžitý start a minimální nároky na RAM.
- **Volitelné chování systémové lišty** — samostatně nastavíte, zda se SimpleWAMP při startu, minimalizaci nebo zavření schová do oznamovací oblasti; minimalizace ve výchozím stavu míří na hlavní panel.
- **Moderní vzhled pro Windows 10/11** — čistá levá ikonová lišta se stavovými ikonami, světlý / tmavý / systémový motiv, ostré škálování Per-Monitor V2 (100–200 %), kompaktní pevné okno a integrace do oznamovací oblasti (tray).
- **Nastavení bez zbytečných kliknutí** — žádné tlačítko Uložit. Porty potvrďte fajfkou nebo klávesou **Enter**; bez potvrzení se po opuštění pole vrátí uložený port. Ostatní nastavení se použijí automaticky a neplatný vstup se bezpečně vrátí.
- **Chytrá detekce obsazených portů** — když port `8080` nebo `3307` drží jiný program, SimpleWAMP ukáže jeho název a PID a jedním kliknutím vás přepne přímo na pole portu.
- **Zvládá mezery i diakritiku** — bez potíží běží ve složkách s mezerami a pro rozšíření PHP si u cest s diakritikou umí automaticky pomoci ASCII aliasem.
- **Bezpečný a soukromý ve výchozím nastavení** — Apache i MariaDB poslouchají jen na loopbacku (`127.0.0.1`), při ukončení se vypínají ladně a aplikace neodesílá žádná data. K internetu se připojí jen po kliknutí na **Stáhnout**.
- **Výměna komponent bez ztráty práce** — zastavíte servery, vyměníte jednu složku a znovu je spustíte. Weby, databáze i nastavení zůstanou a spouštěč může být celou dobu otevřený.
- **Užitečná úvodní stránka** — `http://localhost:8080/` vypíše weby v kořenové složce, ukáže nainstalované verze a `phpinfo()` má na jedno kliknutí.
- **Průhledný a snadno udržovatelný** — čitelné šablony konfigurací v `app/settings/`, logy na jedno kliknutí, a čísla verzí čtená přímo z nainstalovaných souborů.

## Co je uvnitř

| Komponenta | Větev / cíl | Poznámka |
|---|---|---|
| **Spouštěč SimpleWAMP** | .NET Framework 4.8 (x64) | Nativní WinForms GUI, ~400 KB, GPL-3.0 |
| **Apache HTTP Server** | 2.4.x (VS18 x64) | Build Apache Lounge Win64, `mod_rewrite`, `headers`, `expires`, `deflate` |
| **PHP** | 8.4.x Thread Safe (x64) | Další větve 5.6–8.6 se stahují ze spouštěče. 17 zapnutých rozšíření: `curl`, `exif`, `fileinfo`, `gd`, `mbstring`, `mysqli`, `openssl`, `pdo_mysql`, `pdo_pgsql`, `pdo_sqlite`, `pgsql`, `soap`, `sockets`, `sodium`, `sqlite3`, `tidy`, `zip` |
| **MariaDB** | 11.4.x (x64) | Předinicializovaný `utf8mb4` datadir, pouze loopback |
| **phpMyAdmin** | 5.2.x | Připravený na `/phpmyadmin/`, včetně oblíbených a uložených dotazů; pro PHP 5.6–7.1 se stáhne 4.9 |
| **VC++ Runtime** | Přibalené DLL | Přímo vedle binárek — není nutné instalovat Redistributable |

## Rychlý start

**Požadavky:** Windows 10 (verze 1903 nebo novější) nebo Windows 11, 64bit (x64). Není nutné nic doinstalovávat (.NET Framework 4.8 je součástí Windows; knihovny Visual C++ runtime jsou přibalené).

1. Stáhněte ZIP balík a rozbalte jej do zapisovatelné složky.
2. Spusťte `SimpleWAMP.exe`.
3. Otevřete prohlížeč:
   - **Lokální web:** `http://localhost:8080/` (každý web dejte do vlastní složky v `root\`)
   - **phpMyAdmin:** `http://localhost:8080/phpmyadmin/`
   - **MariaDB:** `127.0.0.1:3307` — uživatel `root`, počáteční heslo `simplew`

> Určeno pro lokální vývoj. Pro jakákoli reálná data změňte výchozí heslo `root` a nezpřístupňujte server do nedůvěryhodné sítě.

## Verze PHP

1. Otevřete stránku **Verze PHP** (šipka v levé liště) a vyberte větev.
2. Klikněte na **Stáhnout**. Balíček se stáhne z GitHubu a ověří podle SHA-256.
3. Klikněte na **Použít**. Vybraná verze platí pro všechny weby.

Každá verze má vlastní složku v `components\` a na téže stránce ji můžete smazat. Fungují i původní archivy **x64 Thread Safe** z [windows.php.net](https://windows.php.net/download/): stačí je rozbalit do libovolně pojmenované složky v `components\`.

> PHP 8.1 a starší už nedostává bezpečnostní opravy. Používejte ho jen k testování starých webů na vlastním počítači.

## Výměna ostatních komponent

Balíčky Apache, MariaDB a phpMyAdmin vycházejí v **[SimpleWAMP-components](https://github.com/IDzOR/SimpleWAMP-components)**.

1. Zastavte oba servery.
2. Smažte starou složku komponenty, například `components\apache2`.
3. Rozbalte balíček do složky, ve které je `SimpleWAMP.exe`, a spusťte servery.

Před výměnou MariaDB zazálohujte `data\mysql`. Použít jde i původní archivy výrobců, jen s několika kroky navíc podle [návodu](docs/GUIDE.cs.md).

## Přechod ze starší verze

1. Ukončete starý SimpleWAMP a novou verzi rozbalte do **nové složky**. Nerozbalujte ji přes starou.
2. Před prvním spuštěním nahraďte novou složku `data\mysql` tou starou a ze starého `root` zkopírujte složky s weby. Starý `root\index.php` vynechte, pokud to není vaše vlastní stránka.
3. Od verze 0.6.0 můžete převzít i stažené PHP: zkopírujte složky `components\php-…` a `components\phpmyadmin-4.9`.
4. Spusťte novou verzi a v Nastavení upravte porty a další volby. Starou složku si nechte, dokud weby nezkontrolujete.

Pokud pak phpMyAdmin hlásí nedostupné úložiště nastavení, otevřete odkaz v hlášce a klikněte na **Vytvořit**. Novinky jsou v [seznamu změn](CHANGELOG.md).

## Struktura balíku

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
│   ├── php-8.4/
│   ├── mysql/
│   └── phpmyadmin/
└── app/
    ├── settings/
    │   └── lang/
    ├── logs/
    ├── docs/
    │   ├── GUIDE.md
    │   ├── GUIDE.cs.md
    │   ├── CHANGELOG.md
    │   ├── THIRD-PARTY.md
    │   └── BUILD-INFO.txt
    └── tmp/
```

Weby patří do `root/`. Nastavení spouštěče a šablony jsou v `app/settings/`, logy v `app/logs/` kromě `mysql_error.log`, který je v `data/mysql/` společně s databázemi.

## Dokumentace

Kompletní uživatelský a technický návod — nastavení, výměna komponent, ikona v trayi, řešení problémů, `--selftest` a sestavení ze zdrojových kódů:

- **[Uživatelský a technický návod (Čeština)](docs/GUIDE.cs.md)**
- **[User & Technical Guide (English)](docs/GUIDE.md)**

## Soukromí

SimpleWAMP neobsahuje **žádnou telemetrii, analytiku, účty ani síťové požadavky na pozadí**. Seznam balíčků a samotné balíčky PHP stahuje z GitHubu jen po kliknutí na **Stáhnout**. Oba servery ve výchozím nastavení naslouchají pouze na `127.0.0.1`.

## Licence

Spouštěč SimpleWAMP je šířen pod licencí **[GPL-3.0](LICENSE)**. Přibalené komponenty třetích stran si ponechávají své vlastní licence a odkazy na zdrojové kódy — viz **[THIRD-PARTY.md](THIRD-PARTY.md)**.

© 2026 IDžOR
