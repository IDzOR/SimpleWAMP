# SimpleWAMP — Uživatelský a technický návod

[English](GUIDE.md) · **Čeština**

Přenosné lokální WAMP prostředí pro Windows 10 (1903+) a Windows 11 x64: Apache, PHP, MariaDB, phpMyAdmin a vlastní spouštěč WinForms pro .NET Framework 4.8. Balík se neinstaluje.

## Spuštění na Windows

1. Rozbalte celý ZIP do zapisovatelné složky a spusťte `SimpleWAMP.exe`.
2. Web běží na <http://localhost:8080/> a phpMyAdmin na <http://localhost:8080/phpmyadmin/>. Databáze: `127.0.0.1:3307`, uživatel `root`, počáteční heslo `simplew`. Servery ve výchozím nastavení poslouchají jen na loopbacku. Klientům na síti balík nezpřístupňujte s výchozím heslem; není určený pro produkci.
3. V části **Přehled** (levá ikonová lišta; dole v liště ukazují stav obou serverů dvě neinteraktivní ikony pírka Apache a databáze MariaDB) spouštějte a zastavujte servery samostatně. Zelená pilulka znamená běžící server, jantarová přechod, neodpovídající proces nebo obsazený port (s tlačítkem **Změnit port** přímo v kartě) a šedá zastavený server. Odtud otevřete také localhost, phpMyAdmin, kořenovou složku webu a **Logy**. K dispozici je i ruční restart běžícího Apache i MariaDB (tlačítko restartu je viditelné vždy jen u běžící služby bez konfliktu portu a restartuje pouze daný server; při restartu z Přehledu se vpravo dole nezobrazuje žádná zpráva — průběh ukazuje štítek **Restartuji…** na kartě a modrá ikona v levé liště). Log větší než 10 MiB se před startem archivuje do `.1`.

Ve složce balíku najdete `SimpleWAMP.exe`, licenci `LICENSE`, `README.txt` a složky `root/` (weby), `data/mysql/` (databáze), `components/` (Apache, PHP, MariaDB a phpMyAdmin) a `app/` (nastavení a jazyky v `app/settings/`, logy v `app/logs/`, návod v `app/docs/` a dočasné soubory v `app/tmp/`). Nerozbalujte nový balík přes starý.
V `app/docs/` jsou anglický a český návod, `CHANGELOG.md`, `THIRD-PARTY.md` a `BUILD-INFO.txt`.

### Nastavení

V části **Nastavení** lze změnit porty, složku webu, jazyk, motiv a volby startu či zavírání. Porty musí být různé a v rozsahu 1–65535. Kliknutím na fajfku vedle pole nebo stiskem **Enter** uložíte i obsazený port. Pokud pole opustíte bez potvrzení, změna se zahodí a vrátí se uložený port. Neplatný údaj vyvolá chybu; po opuštění pole se krátce zobrazí zpráva o obnovení. Při psaní se obsazený port označí jantarovým rámečkem a zobrazí se zpráva s názvem programu, pokud je známý. Po potvrzení se krátce zobrazí **Použito**; pokud je uložený port stále obsazený, zůstane jen jantarový rámeček. Potvrzení restartuje službu, jejíž port jste změnili, pokud běžela. Pokud je nový port obsazený, služba zůstane zastavená a **Přehled** zobrazí kartu **Port obsazený**. Zastavená služba se nespouští. Změna portu MariaDB také ladně reloadne běžící Apache, aby PHP převzalo nové `mysqli.default_port`.

Kořen webu se nadále použije stiskem **Enter** nebo opuštěním pole. Musí to být existující složka mimo kořen balíku, jeho nadřazené složky a `data/`, `components/`, `app/` včetně jejich podsložek. Jiná platná složka uvnitř balíku se uloží relativně (např. `root_directory={path}/root`), aby šel balík přesunout. Změna kořene webu provede ladný reload běžícího Apache. Jazyk, motiv a volby startu či systémové lišty se použijí ihned bez restartu serverů. Změny zapisují `app/settings/simplewamp.ini` a přegenerují konfigurace. Při ruční úpravě měňte šablony v `app/settings/`, ne vygenerované soubory v adresářích komponent.

Okno lze táhnout levým tlačítkem myši za libovolnou neinteraktivní plochu, včetně karet a textu. Pole, tlačítka, přepínače, nabídky a odkazy fungují beze změny.

### Verze PHP

Stránka **Verze PHP** (šipka v levé liště) ukazuje všechny nabízené větve. Plná dlaždice se právě používá, dlaždice s fajfkou je stažená a čárkovanou lze stáhnout. Kliknutí verzi jen vybere; akce jsou na tlačítkách pod dlaždicemi.

- **Stáhnout** je jediné místo, kde se SimpleWAMP připojuje k internetu. Načte seznam balíčků z GitHubu, stáhne vybranou větev, ověří SHA-256 a uloží ji do vlastní složky, například `components/php-8.6`. Používat se začne až tlačítkem **Použít**.
- **Použít** přepne všechny weby najednou a restartuje jen Apache; právě běžící požadavky se nejpozději po několika sekundách ukončí. Pokud Apache s novou verzí nenaběhne, vrátí se předchozí.
- **Smazat** odstraní složku verze. Weby a databáze zůstanou. Používanou verzi smazat nejde.
- PHP 8.2 a starší už nedostává bezpečnostní opravy. Používejte ho jen k testování starých webů. Verze, které skončí podpora, se na stránce sama přesune mezi nepodporované. S PHP 5.6 až 7.1 se poprvé stáhne i phpMyAdmin 4.9, protože novější tato PHP nepodporuje.
- **Zobrazovat chyby PHP** určuje, zda se chyby a varování vypisují do stránky. Vypněte ho, když starý web vypisuje varování; skryjí se i závažné chyby, takže rozbitý web může ukázat prázdnou stránku. Vše zůstává v logu PHP. Web si může výpis chyb zapnout sám. Restartuje jen Apache.
- **Přísný režim MariaDB** odmítá nepřesná data. Vypněte ho (prázdný `sql_mode`), když starý web ukládá třeba prázdný text do číselného pole. Restartuje jen MariaDB a platí pro všechny databáze.

Jedno `app/settings/php.ini` platí pro všechny verze. Rozšíření, která některá verze nemá, se u ní přeskočí.

**Vlastní PHP:** rozbalte archiv z [windows.php.net](https://windows.php.net/download/) do libovolně pojmenované složky v `components/`. Musí to být varianta **x64 Thread Safe**. Spouštěč pozná PHP podle souborů, ne podle názvu složky, a potřebné nastavení pro Apache si vytvoří v `app/tmp/php`; archiv nemění. Nevhodné nebo neúplné PHP označí a napíše důvod. Ze dvou složek stejné větve použije novější. PHP 5 z php.net potřebuje navíc `msvcr110.dll` z Visual C++ 2012 x64.

### Balíčky komponent

Hotové balíčky podporovaných větví jsou v [SimpleWAMP-components](https://github.com/IDzOR/SimpleWAMP-components/releases). Zastavte oba servery, smažte starou složku komponenty (například `components/apache2`), rozbalte ZIP do složky, ve které je `SimpleWAMP.exe`, a spusťte servery. Weby, databáze a nastavení zůstanou zachované. Verze PHP se nejsnáz přidávají na stránce **Verze PHP**. Zbytek kapitoly platí jen pro původní archivy výrobců.

### Ruční výměna komponent

Verze v části **O programu** se čtou přímo ze skutečných souborů (`httpd.exe`, `php.exe`, `mariadbd.exe`, `components/phpmyadmin/RELEASE-DATE-*` nebo `Version.php`/`package.json`, `vcruntime140.dll`); `app/docs/BUILD-INFO.txt` je pouze záložní zdroj. Při startu spouštěč kontroluje přítomnost základních souborů (`components/apache2/bin/httpd.exe`, použitelné PHP v některé složce `components/`, `components/mysql/bin/mariadbd.exe`, `components/phpmyadmin/index.php`, `data/mysql/mysql/`) a při chybějících částech vypíše srozumitelnou hlášku.

- **Co nahrazovat:** zastavte oba servery a ukončete SimpleWAMP. Vyměňte pouze složku příslušné komponenty (`components/apache2/`, složku PHP, `components/mysql/` nebo `components/phpmyadmin/`). U Apache, PHP a MariaDB zachovejte nebo nahraďte odpovídající VC++ knihovny podle bodu níže.
- **Apache:** zkopírujte obsah adresáře `Apache24/` z originálního ZIPu přímo do `components/apache2/`, ne adresář `Apache24/` samotný.
- **PHP:** stačí rozbalit archiv do nové složky v `components/`, viz **Verze PHP** výše. Certifikáty pro HTTPS jsou společné v `app/settings/cacert.pem`.
- **MariaDB:** vyměňte `components/mysql/`; `data/` nechte na místě.
- **Cesty ze šablon mimo upstream archivy:**
  <!-- TEMPLATE_PATHS --> Uživatelská data jsou v `data/mysql`.
  <!-- TEMPLATE_PATHS --> Při běhu se používají či vznikají `app/tmp`, `app/tmp/httpd.pid`, `app/logs/error.log`, `app/logs/access.log`, `app/logs/php_error.log` a `data/mysql/mysql_error.log`. Tyto soubory ze starých složek komponent nekopírujte.
  Kořen webu a případný `cgi-bin` se řídí vaším nastavením, nikoli obsahem ZIPu komponenty.
- **Na co nikdy nesahat:** nepřepisujte `root/` (weby), `data/` (databáze v `data/mysql/`) ani `app/` (nastavení, logy a návod). Nastavení phpMyAdmin je v `app/settings/phpmyadmin.php`; při výměně phpMyAdmin zkopírujte jen malý soubor `components/phpmyadmin/config.inc.php`, který na něj odkazuje. Dočasnou složku `app/tmp/phpmyadmin/` vytvoří spouštěč, pokud chybí.
- **Kompatibilita větví:** podporované větve jsou Apache **2.4.x** (x64), PHP **5.6 až 8.6 Thread Safe (TS) x64**, MariaDB **11.4.x** (x64) a phpMyAdmin **5.2.x** (pro PHP 5.6 až 7.1 **4.9.x**). Jiná větev může vyžadovat úpravu šablon v `app/settings/`.
- **Chybějící systémové tabulky:** pokud chybí `data/mysql/mysql/`, aplikace i Apache dál fungují, ale neběží MariaDB. Ukončete SimpleWAMP a obnovte `data/mysql/` ze zálohy. Pokud žádné databáze nepotřebujete obnovit, rozbalte nový balík do jiné složky. Spouštěč prázdnou databázi nevytváří.
- **MariaDB nelze downgradovat:** formát datového adresáře `data/mysql/` je dopředný. Před každou aktualizací MariaDB si zazálohujte `data/mysql/` nebo udělejte SQL dump (`mariadb-dump`).
- **Párování VC++ runtime:** novější buildy Apache a PHP (např. VS17/VS18) můžou vyžadovat přibalený Microsoft Visual C++ runtime stejné nebo novější verze, než se kterou byly přeloženy. Při chybě načtení DLL aktualizujte i knihovny Microsoft Visual C++ (`vcruntime140.dll`, `vcruntime140_1.dll`, `msvcp140.dll`) ve třech složkách: `components\apache2\bin\`, složka PHP (například `components\php-8.4\`) a `components\mysql\bin\`.
- **Když něco selže:** zkontrolujte `app/logs/simplewamp.log`, `app/logs/apache-console.log`, `app/logs/mariadb-console.log`, `app/logs/error.log`, `app/logs/access.log`, `app/logs/php_error.log` a `data/mysql/mysql_error.log`, případně spusťte `SimpleWAMP.exe --selftest`.

### Oznamovací oblast (tray)

Ikona má ve všech stavech jednotný tvar (tři plné pruhy na průhledném pozadí) a stav rozlišuje barvou pruhů i tooltipem po najetí myší: **zelená** (oba servery běží), **jantarová** (běží jen jeden server nebo některý běžící server neodpovídá), **červená** (nic neběží a alespoň jeden server skončil chybou nebo konfliktem portu), **tyrkysový, modrý a fialový pruh** jako na ikoně aplikace (vše normálně zastaveno) a **modrá** (spouštění nebo zastavování). V kontextové nabídce jsou odkazy, hromadný start/stop, **Zobrazit** a **Ukončit**. Křížek okno standardně schová do traye, servery běží dál. **Ukončit** je nejdřív zkusí vypnout ladně. Okno lze znovu zobrazit i dvojklikem na ikonu nebo druhým spuštěním spouštěče ze stejné složky. V části **Nastavení → Chování** volba **Spouštět v systémové liště** spustí aplikaci se skrytým oknem, **Minimalizovat do systémové lišty** přesune okno po stisku tlačítka Minimalizovat do oznamovací oblasti místo na hlavní panel (ve výchozím stavu vypnuto) a **Zavírat do systémové lišty** určuje chování křížku. Přepínače jsou nezávislé a použijí se hned, bez restartu serverů.

### Motivy, DPI a známá omezení

Motiv může být světlý, tmavý (odstín „Střední“) nebo podle nastavení aplikací ve Windows. Spouštěč je nastavený na PerMonitorV2 a počítá rozložení deterministicky jedním měřítkem bez AutoScale dohadů (včetně reakce na `WM_DPICHANGED`). Pro testování v CI lze přepsat měřítko rozložení proměnnou prostředí `SIMPLEWAMP_TEST_DPI=100|125|150|175|200` (není dostupná z GUI).

Mezery v cestě nejsou překážkou. U cesty s diakritikou spouštěč zkusí pro PHP nejdřív ASCII krátkou cestu (8.3), potom adresářový junction v zapisovatelném umístění s ASCII cestou (`LocalAppData` nebo `ProgramData`; bez administrátora, pokud tam účet smí zapisovat). Alias se používá jen v konfiguraci PHP; vlastní cesty Apache a MariaDB zůstávají původní. Pokud není dostupný žádný alias, servery nastartují s původními cestami a spouštěč upozorní, že rozšíření jako `mysqli` se nemusejí načíst. Řešení je přesunout celý balík do složky bez diakritiky; mezery nevadí. Úplnou cestu k rozbalené složce balíku volte dlouhou nejvýše zhruba 130 znaků. Nejdelší relativní cesta v balíku má asi 127 znaků a některé nástroje ve Windows při rozbalování stále uplatňují limit `MAX_PATH`.

Windows CI ověřuje `mysqli` a SQL dotaz v cestách s mezerami a v cestách s diakritikou s ASCII junction nebo krátkým názvem 8.3, pokud ho prostředí podporuje. Samostatný test bez ASCII aliasu ověřuje, že HTTP funguje a spouštěč zobrazí varování.

Použijte zapisovatelnou složku. Šablony se běžně čtou v UTF-8. Pokud šablona není platné UTF-8, spouštěč oznámí dotčený soubor a zkusí kódovou stránku Windows ANSI; vygenerované soubory zůstanou v UTF-8.

Balík neobsahuje `app/settings/simplewamp.ini`. Při prvním spuštění (i s `--selftest`) jej spouštěč vytvoří s výchozím nastavením a použije češtinu pro české rozhraní Windows, jinak angličtinu. Pokud `simplewamp.ini` už existuje, spouštěč jej načte a ponechá beze změny, pokud nemusí nahradit neplatný kořen webu. Starý adresář MySQL do `data/mysql/` nekopírujte; použijte export a import SQL.

### Samotest (`--selftest`)

Samotest bez grafického okna spusťte v PowerShellu takto:

```powershell
$p = Start-Process .\SimpleWAMP.exe -ArgumentList '--selftest' -NoNewWindow -Wait -PassThru
$p.ExitCode
```

Pokud jste změnili heslo k MariaDB, před spuštěním nastavte `SIMPLEWAMP_SELFTEST_PASSWORD` v prostředí spouštěče místo zadávání hesla na příkazové řádce. Samotest předá heslo klientovi MariaDB jen v jeho prostředí (`MYSQL_PWD`).

Kód `0` znamená, že oba servery nastartovaly, HTTP a PHP i přihlášení k MariaDB fungovaly, oba servery se vypnuly ladně a nezůstaly žádné jejich procesy. Výsledek se zapisuje i do `app/logs/simplewamp.log`. Pokud chybí systémové tabulky MariaDB, samotest oznámí chybějící součást a skončí kódem `1` bez spuštění serverů.

## Sestavení a verze

Spouštěč lze sestavit na Linuxu i Windows s .NET SDK 10. Sestavovací skript potřebuje Python 3.12+ (jen standardní knihovna). Na Linuxu se datadir vytváří Linuxovým buildem téže verze MariaDB; na Windows nativním instalátorem MariaDB bez registrace služby.

```sh
dotnet build -c Release
dotnet test launcher/Tests -c Release --no-build
python3 tests/test_build.py -v
python3 build/build.py             # dist/SimpleWAMP-…/ a dist/SimpleWAMP-….zip
```

Výstup spouštěče je `launcher/App/bin/Release/net48/SimpleWAMP.exe`. Sestavovací skript spouštěč přeloží a ověří jeho verzi proti souboru `VERSION`, jedinému zdroji verze. Archiv se jmenuje `SimpleWAMP-X.Y.Z.zip` a jeho kořen `SimpleWAMP-X.Y.Z`. `app/docs/BUILD-INFO.txt` uvádí `Build commit: <sha7>`, `Version: X.Y.Z` a verze a hashe komponent. Volba `--build-commit <sedm malých hex znaků>` určuje revizi; bez ní se bere prvních sedm znaků Git HEAD. V části **O programu** se zobrazuje `SimpleWAMP  vX.Y.Z`, v logu `SimpleWAMP X.Y.Z`. EXE ukládá pevnou číselnou verzi souboru jako `X.Y.Z.0` a oba textové údaje `FileVersion` a `ProductVersion` jako `X.Y.Z`. Skript ověřuje publikované SHA-256, úplnost PE závislostí, kompatibilitu VC++ runtime a strukturu balíku. Distribuovaný balík neobsahuje pomocný soubor `SimpleWAMP.exe.config`. Volitelný `tests/test_linux.py dist/<složka-balíku>` ověří balík na Linuxu bez spuštění Windows binárek.

Každý předaný balík dostane novou verzi `MAJOR.MINOR.PATCH`: PATCH pro opravu nebo drobnou změnu, MINOR pro novou funkci, MAJOR pro nekompatibilní změnu. Změňte `VERSION` a `CHANGELOG.md` v jednom commitu. Po úspěšném CI vytvořte nad tímto commitem anotovaný tag `vX.Y.Z`. Zveřejnění tagu spustí release workflow: ověří shodu tagu se souborem `VERSION` a sestaví koncept předběžného vydání.

Linuxová CI sestavuje spouštěč a ověřuje i strukturu zkušebního balíku. Workflow `windows-latest` sestavuje nativní ZIP, kontroluje jej po rozbalení, pouští samotest, ověřuje opakovaný start MariaDB, násilné ukončení spouštěče, souběh dvou kopií, cesty s diakritikou i snímky reálného okna pro DPI 100–200 %, světlý/tmavý motiv a češtinu/angličtinu.

## Licence

Spouštěč je pod licencí GPL-3.0 (viz `LICENSE`); samostatně přibalené komponenty mají vlastní licence a zdroje v `app/docs/THIRD-PARTY.md`.
