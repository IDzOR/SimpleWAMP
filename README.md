# SimpleWAMP

Přenosné vývojové prostředí pro Windows 10 (1903+) a Windows 11 x64: Apache, PHP, MariaDB, phpMyAdmin a vlastní spouštěč WinForms pro .NET Framework 4.8. Nový balík se neinstaluje a nevyžaduje původní USBWebserver.

## Spuštění na Windows

1. Rozbalte celý ZIP do zapisovatelné složky a spusťte `SimpleWAMP.exe`.
2. Web běží na <http://localhost:8080/> a phpMyAdmin na <http://localhost:8080/phpmyadmin/>. Databáze: `127.0.0.1:3307`, uživatel `root`, počáteční heslo `simplew`. Servery ve výchozím nastavení poslouchají jen na loopbacku. Klientům na síti balík nezpřístupňujte s výchozím heslem; není určený pro produkci.
3. V části **Přehled** (levá ikonová lišta; dole v liště ukazují stav obou serverů dvě neinteraktivní ikony pírka Apache a databáze MariaDB) spouštějte a zastavujte servery samostatně. Zelená pilulka znamená běžící server, jantarová přechod, neodpovídající proces nebo obsazený port (s tlačítkem **Změnit port** přímo v kartě) a šedá zastavený server. Odtud otevřete také localhost, phpMyAdmin, kořenovou složku webu a **Logy**. K dispozici je i ruční restart běžícího Apache. Log větší než 10 MiB se před startem archivuje do `.1`.

### Nastavení

V části **Nastavení** lze změnit porty, složku webu, jazyk (čeština / angličtina), motiv a volby startu či zavírání. Tlačítko Uložit není potřeba: přepínače a výběry se použijí ihned, porty a kořen webu po stisku **Enter** nebo opuštění pole (jen při platné hodnotě). Porty musí být různé a v rozsahu 1–65535; kořen webu musí být existující složka. Po opuštění neplatného pole se obnoví poslední uložená hodnota a zpráva vpravo dole změnu krátce oznámí. Vyberete-li složku uvnitř balíku, uloží se relativně (např. `root_directory={path}/root`), aby šel balík přesunout. Změna zapíše `settings/simplewamp.ini`, přegeneruje konfigurace a restartuje jen dotčený běžící server: změna portu Apache restartuje Apache, změna kořene webu provede ladný reload Apache, a změna portu MariaDB restartuje MariaDB a zároveň ladně reloadne běžící Apache (aby se aktualizovalo `mysqli.default_port` v PHP). Jazyk, motiv a volby startu či traye servery nerestartují. Upravujete-li konfiguraci ručně, měňte šablony v `settings/`, ne vygenerované soubory v adresářích komponent.

### Ruční výměna komponent (Manual component swap)

Verze v části **O programu** se čtou přímo ze skutečných souborů (`httpd.exe`, `php.exe`, `mariadbd.exe`, `phpmyadmin/RELEASE-DATE-*` nebo `Version.php`/`package.json`, `vcruntime140.dll`); `BUILD-INFO.txt` je pouze záložní zdroj. Při startu spouštěč kontroluje přítomnost základních souborů (`apache2/bin/httpd.exe`, `php/php.exe`, `php/ext`, `mysql/bin/mariadbd.exe`, `phpmyadmin/index.php`) a při chybějících částech vypíše srozumitelnou hlášku.

- **Co nahrazovat (vždy po úplném zastavení serverů a ukončení spouštěče):** programové soubory v `apache2/` (kromě vlastních logů), `php/`, `mysql/bin/` a `mysql/share/`, `phpmyadmin/` (před rozbalením nové verze starou složku `phpmyadmin/` smažte, ale ponechte `config.inc.php`) a případně přibalené VC++ runtime DLL (`vcruntime140.dll`, `vcruntime140_1.dll`, `msvcp140.dll`) v `apache2/bin/`, `php/` a `mysql/bin/`.
- **Na co nikdy nesahat:** `mysql/data/` (vaše databáze), `root/` (vaše weby), `settings/` (šablony a `simplewamp.ini`) a `logs/`.
- **Kompatibilita větví:** držte stejnou hlavní/vedlejší větev — Apache **2.4.x** (x64), PHP **8.4.x Thread Safe (TS) x64** včetně odpovídajícího `php8apache2_4.dll`, MariaDB **11.4.x** (x64) a phpMyAdmin **5.2.x**. Jiná větev může vyžadovat úpravu šablon v `settings/`.
- **MariaDB nelze downgradovat:** formát datového adresáře `mysql/data/` je dopředný. Před každou aktualizací MariaDB si zazálohujte `mysql/data/` nebo udělejte SQL dump (`mariadb-dump`).
- **Párování VC++ runtime:** novější buildy Apache a PHP (např. VS17) vyžadují přibalený Microsoft Visual C++ runtime stejné nebo novější verze, než se kterou byly přeloženy — při chybě načtení DLL aktualizujte i app-local `vcruntime140*.dll` / `msvcp140.dll`.
- **Když něco selže:** zkontrolujte `logs/simplewamp.log`, `logs/apache-console.log`, `logs/mariadb-console.log`, `apache2/logs/error.log`, `apache2/logs/php_error.log` a `mysql/data/mysql_error.log`, případně spusťte `SimpleWAMP.exe --selftest`.

### Oznamovací oblast (tray)

Ikona má ve všech stavech jednotný tvar (tři plné pruhy na průhledném pozadí) a stav rozlišuje barvou pruhů i tooltipem po najetí myší: **zelená** (oba servery běží), **jantarová** (běží jen jeden server nebo některý běžící server neodpovídá), **červená** (nic neběží a alespoň jeden server skončil chybou nebo konfliktem portu), **tyrkysový, modrý a fialový pruh** jako na ikoně aplikace (vše normálně zastaveno) a **modrá** (spouštění nebo zastavování). V kontextové nabídce jsou odkazy, hromadný start/stop, **Zobrazit** a **Ukončit**. Křížek okno standardně schová do traye, servery běží dál. **Ukončit** je nejdřív zkusí vypnout ladně. Okno lze znovu zobrazit i dvojklikem na ikonu nebo druhým spuštěním spouštěče ze stejné složky. Volba **Spouštět minimalizovaně do traye** schová okno i při startu.

### Motivy, DPI a známá omezení

Motiv může být světlý, tmavý (odstín „Střední“) nebo podle nastavení aplikací ve Windows. Spouštěč je nastavený na PerMonitorV2 a počítá rozložení deterministicky jedním měřítkem bez AutoScale dohadů (včetně reakce na `WM_DPICHANGED`). Pro testování v CI lze přepsat měřítko rozložení proměnnou prostředí `SIMPLEWAMP_TEST_DPI=100|125|150|175|200` (není dostupná z GUI). Pro ověření skutečného DPI, titulního pruhu a traye použijte [ruční checklist](docs/MANUAL-CHECKLIST.md). Artefakt `ui-real` zachycuje skutečné okno na runneru při prvním spuštění při testovacích měřítkách 100/125/150/200 % ve světlém i tmavém motivu a v češtině i angličtině (včetně automatické kontroly, že karty serverů nejsou prázdné). Artefakt `ui-screenshots` obsahuje 36 snímků klientské plochy v náhledovém režimu (`--render-screenshots`).

Mezery v cestě nejsou překážkou. U cesty s diakritikou spouštěč zkusí pro PHP nejdřív ASCII krátkou cestu (8.3), potom adresářový junction v zapisovatelném umístění s ASCII cestou (`LocalAppData` nebo `ProgramData`; bez administrátora, pokud tam účet smí zapisovat). Alias se používá jen v konfiguraci PHP; vlastní cesty Apache a MariaDB zůstávají původní. Pokud není dostupný žádný alias, servery nastartují s původními cestami a spouštěč upozorní, že rozšíření jako `mysqli` se nemusejí načíst. Řešení je přesunout celý balík do složky bez diakritiky; mezery nevadí.

CI zkouší přes Apache skutečné `mysqli`, TCP přihlášení k MariaDB a `SELECT VERSION()`. Použitý mechanismus a systémovou kódovou stránku zapisuje do logů. Samostatný test bez aliasu ověřuje, že oba servery běží, HTTP vrací 200, spouštěč zobrazí a zaloguje varování a řádně skončí, přestože se `mysqli` nenačte. PASS tohoto testu potvrzuje očekávané omezení, nikoli funkčnost `mysqli`.

<!-- AC9_RESULT --> AC-9: Na `windows-latest` bylo ověřeno funkční `mysqli` a SQL v cestě s mezerami, pod `Public/Documents` a v cestě s diakritikou přes ASCII junction i přes ASCII alias 8.3. U testované cesty s diakritikou bez jakéhokoli aliasu funguje HTTP, spouštěč zobrazí varování a `mysqli` se nenačte; CI běh 47554897600 (commit 77e4c96; Apache 2.4.71, PHP 8.4.28, MariaDB 11.4.14), viz CI artefakt `ac9-path-result`.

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
