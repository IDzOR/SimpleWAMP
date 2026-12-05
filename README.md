# SimpleWAMP

Přenosné vývojové prostředí pro Windows 10 (1903+) a Windows 11 x64: Apache, PHP, MariaDB, phpMyAdmin a vlastní spouštěč WinForms pro .NET Framework 4.8. Nový balík se neinstaluje a nevyžaduje původní USBWebserver.

## Spuštění na Windows

1. Rozbalte celý ZIP do zapisovatelné složky a spusťte `SimpleWAMP.exe`.
2. Web běží na <http://localhost:8080/> a phpMyAdmin na <http://localhost:8080/phpmyadmin/>. Databáze: `127.0.0.1:3307`, uživatel `root`, počáteční heslo `usbw`. Servery ve výchozím nastavení poslouchají jen na loopbacku. Klientům na síti balík nezpřístupňujte s výchozím heslem; není určený pro produkci.
3. V části **Obecné** spouštějte a zastavujte servery samostatně. Zelená znamená běžící server, žlutá přechod nebo neodpovídající běžící proces a červená zastavený server. Odtud otevřete také localhost, phpMyAdmin, kořenovou složku webu a **Logy**. K dispozici je i ruční restart běžícího Apache. Log větší než 10 MiB se před startem archivuje do `.1`.

### Nastavení

V části **Nastavení** lze změnit porty, složku webu, jazyk (čeština / angličtina), motiv a volby startu či zavírání. Porty musí být různé a v rozsahu 1–65535. Vyberete-li složku uvnitř balíku, uloží se relativně (např. `root_directory={path}/root`), aby šel balík přesunout. **Uložit** zapíše `settings/simplewamp.ini`, přegeneruje konfigurace a restartuje jen dotčený běžící server: Apache při změně portu nebo kořene webu, MariaDB jen při změně jejího portu. Jazyk, motiv a volby startu či traye servery nerestartují. Toto je rozhodnutí uživatele R3 (varianta A) místo doslovného pravidla F-6 v původní SPEC. Po změně portu databáze použije phpMyAdmin nový port hned; jiné PHP aplikace závislé na `mysqli.default_port` uvidí novou výchozí hodnotu až po příštím načtení PHP konfigurace v Apache. Upravujete-li konfiguraci ručně, měňte šablony v `settings/`, ne vygenerované soubory v adresářích komponent.

### Oznamovací oblast (tray)

Ikona je zelená, pokud běží oba servery, žlutá při přechodu a červená, pokud alespoň jeden neběží. V kontextové nabídce jsou odkazy, hromadný start/stop, **Zobrazit** a **Ukončit**. Křížek okno standardně schová do traye, servery běží dál. **Ukončit** je nejdřív zkusí vypnout ladně. Okno lze znovu zobrazit i dvojklikem na ikonu nebo druhým spuštěním spouštěče ze stejné složky. Volba **Spouštět minimalizovaně do traye** schová okno i při startu.

### Motivy, DPI a známá omezení

Motiv může být světlý, tmavý nebo podle nastavení aplikací ve Windows. Spouštěč je nastavený na PerMonitorV2. Pro ověření skutečného DPI, titulního pruhu a traye použijte [ruční checklist](docs/MANUAL-CHECKLIST.md). Artefakt `ui-screenshots` obsahuje snímky klientské plochy při **simulovaném** škálování 100, 150 a 200 %, nikoli důkaz skutečného DPI. Artefakt `ui-real` zachycuje skutečné okno na runneru při 100 % DPI, při prvním spuštění a po Uložit, ve světlém i tmavém motivu.

Mezery v cestě nejsou překážkou. U cesty s diakritikou spouštěč zkusí pro PHP nejdřív ASCII krátkou cestu (8.3), potom adresářový junction v zapisovatelném umístění s ASCII cestou (`LocalAppData` nebo `ProgramData`; bez administrátora, pokud tam účet smí zapisovat). Alias se používá jen v konfiguraci PHP; vlastní cesty Apache a MariaDB zůstávají původní. Pokud není dostupný žádný alias, servery nastartují s původními cestami a spouštěč upozorní, že rozšíření jako `mysqli` se nemusejí načíst. Řešení je přesunout celý balík do složky bez diakritiky; mezery nevadí.

CI zkouší přes Apache skutečné `mysqli`, TCP přihlášení k MariaDB a `SELECT VERSION()` v cestě s mezerami, v cestě s diakritikou (`Složka Čeština`) a pod `Public/Documents`. Zaznamenává použitý mechanismus a systémovou kódovou stránku do logů a výsledek do artefaktu `ac9-path-result`, včetně kopie tohoto README. `FAIL (known-limitation)` není PASS: znamená, že alias nebyl dostupný, HTTP odpovídalo a oba servery běžely ještě před potvrzením varování, ale sonda prokázala chybějící `mysqli`. Pouze toto zdokumentované omezení neukončí CI chybou; selhání startu nebo sondy s vybraným aliasem se normálně hlásí jako chyba.

<!-- AC9_RESULT --> AC-9: [Windows CI 47551556480](https://github.com/IDzOR/SimpleWAMP/actions/runs/47551556480) (`de41fe5`, Apache 2.4.71 / PHP 8.4.28 / MariaDB 11.4.14) ověřil `mysqli` a SQL pro mezery i `Public/Documents`. `Složka Čeština` tehdy neprošla (nedostupná ASCII 8.3 a timeout startu); nové řešení zatím čeká na Windows CI.

Použijte zapisovatelnou složku. Šablony se běžně čtou v UTF-8. Pokud šablona není platné UTF-8, spouštěč oznámí dotčený soubor a zkusí kódovou stránku Windows ANSI; vygenerované soubory zůstanou v UTF-8.

Balík neobsahuje `settings/simplewamp.ini`. Při prvním spuštění (i s `--selftest`) jej spouštěč vytvoří s výchozím nastavením a použije češtinu pro české rozhraní Windows, jinak angličtinu. Pro přenos nastavení z USBWebserveru zkopírujte před prvním spuštěním svůj `usbwebserver.ini` do `settings/`: podporované hodnoty se převedou do nového INI a starý soubor se nezmění. Existující `simplewamp.ini` má vždy přednost a spouštěč jej při startu nepřepisuje. Starý adresář MySQL `data/` nekopírujte; použijte export a import SQL.

Samotest bez grafického okna spusťte v PowerShellu takto:

```powershell
$p = Start-Process .\SimpleWAMP.exe -ArgumentList '--selftest' -NoNewWindow -Wait -PassThru
$p.ExitCode
```

Pokud jste změnili heslo k MariaDB, před spuštěním nastavte `SIMPLEWAMP_SELFTEST_PASSWORD` v prostředí launcheru místo zadávání hesla na příkazové řádce. Samotest předá heslo klientovi MariaDB jen v jeho prostředí (`MYSQL_PWD`).

Kód `0` znamená, že oba servery nastartovaly, HTTP a PHP i přihlášení k MariaDB fungovaly, oba servery se vypnuly ladně a nezůstaly žádné jejich procesy. Výsledek se zapisuje i do `logs/simplewamp.log`.

## Sestavení a testy

Spouštěč lze sestavit na Linuxu i Windows s .NET SDK 10. Sestavovací skript potřebuje Python 3.12+ (na Linuxu také funguje s Pythonem dodávaným s podporou tar extraction filters). Na Linuxu se datadir vytváří Linuxovým buildem téže verze MariaDB; na Windows nativním instalátorem MariaDB bez registrace služby.

```sh
dotnet build -c Release
dotnet test launcher/Tests -c Release --no-build
python3 tests/test_build.py -v
python3 build/build.py --launcher new             # dist/SimpleWAMP-…/ a dist/SimpleWAMP-….zip
```

Výstup spouštěče je `launcher/App/bin/Release/net48/SimpleWAMP.exe` a `.exe.config`. Balík používá standardní názvy `apache2/bin/httpd.exe` a `mysql/bin/mariadbd.exe`. Skript ověřuje publikované SHA-256, úplnost PE závislostí a kompatibilitu VC++ runtime, kde je dostupné lokální PHP ověřuje šablony. `BUILD-INFO.txt` uvádí verze a hashe. Volitelný lokální `tests/test_linux.py dist/<složka-balíku>` potřebuje PHP, Apache, Linuxový bintar MariaDB z cache sestavení (`.cache/x/mariadb_linux-<digest>/` nebo legacy `.cache/x/mariadb_linux/`; pro nestandardní umístění předejte `--cache`) a ověřuje sestavený balík bez spuštění Windows binárek.

Původní kompatibilní sestavení na Linuxu zůstává k dispozici; vyžaduje uživatelem dodaný archiv a není součástí nového balíku:

```sh
python3 build/build.py --usbw-zip 'USBWebserver v8.6.zip'
```

Linuxová CI sestavuje launcher a pouští testy. Workflow `windows-latest` je určeno pro nativní sestavení ZIPu, samotest, opakovaný start MariaDB, násilné ukončení spouštěče a souběh dvou kopií. Scénář AC-7 používá pouze při explicitním spuštění `--ci-exit-event <GUID>` jednorázově vytvořený pojmenovaný event, který volá stejnou cestu jako **Ukončit** v trayi; nezávisí na zavření hlavního okna.

Spouštěč je pod licencí [GPL-3.0](LICENSE); samostatně přibalené komponenty mají [vlastní licence a zdroje](THIRD-PARTY.md).
