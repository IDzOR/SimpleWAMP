# SimpleWAMP

Přenosné vývojové prostředí pro Windows 10 (1903+) a Windows 11 x64: Apache, PHP, MariaDB, phpMyAdmin a vlastní spouštěč WinForms pro .NET Framework 4.8. Nový balík se neinstaluje a nevyžaduje původní USBWebserver.

## Spuštění na Windows

1. Rozbalte celý ZIP do zapisovatelné složky a spusťte `SimpleWAMP.exe`.
2. Web běží na <http://localhost:8080/> a phpMyAdmin na <http://localhost:8080/phpmyadmin/>. Databáze: `127.0.0.1:3307`, uživatel `root`, počáteční heslo `usbw`. Servery ve výchozím nastavení poslouchají jen na loopbacku. Klientům na síti balík nezpřístupňujte s výchozím heslem; není určený pro produkci.
3. V okně lze servery spustit a zastavit samostatně. Zavření okna nebo **Akce → Ukončit** se je nejdřív pokusí vypnout ladně. **Akce → Restartovat Apache** znovu načte vygenerovanou konfiguraci Apache. Nabídka **Logy** otevírá jednotlivé logy; soubory větší než 10 MiB se před startem archivují do `.1`.

Porty, document root, jazyk a automatický start nastavíte v `settings/simplewamp.ini`; po změně balík znovu spusťte. `root_directory={path}/root` odkazuje na složku uvnitř balíku. Upravujte šablony v `settings/`, ne runtime konfiguraci v adresářích komponent. R1 zatím nemá grafický panel nastavení ani tray; motivy, DPI a další GUI funkce patří do R2.

Balík neobsahuje `settings/simplewamp.ini`. Při prvním spuštění (i s `--selftest`) jej spouštěč vytvoří s výchozím nastavením. Pro přenos nastavení z USBWebserveru zkopírujte před prvním spuštěním svůj `usbwebserver.ini` do `settings/`: podporované hodnoty se převedou do nového INI a starý soubor se nezmění. Existující `simplewamp.ini` má vždy přednost a spouštěč jej při startu nepřepisuje. Starý adresář MySQL `data/` nekopírujte; použijte export a import SQL.

Samotest bez grafického okna spusťte v PowerShellu takto (při změně hesla lze přidat `--root-password <pw>`):

```powershell
$p = Start-Process .\SimpleWAMP.exe -ArgumentList '--selftest' -NoNewWindow -Wait -PassThru
$p.ExitCode
```

Kód `0` znamená, že oba servery nastartovaly, HTTP a PHP i přihlášení k MariaDB fungovaly, oba servery se vypnuly ladně a nezůstaly žádné jejich procesy. Výsledek se zapisuje i do `logs/simplewamp.log`.

## Sestavení a testy

Spouštěč lze sestavit na Linuxu i Windows s .NET SDK 10. Sestavovací skript potřebuje Python 3.12+ (na Linuxu také funguje s Pythonem dodávaným s podporou tar extraction filters). Na Linuxu se datadir vytváří Linuxovým buildem téže verze MariaDB; na Windows nativním instalátorem MariaDB bez registrace služby.

```sh
dotnet build -c Release
dotnet test launcher/Tests -c Release --no-build
python3 tests/test_build.py -v
python3 build/build.py --launcher new             # dist/SimpleWAMP-…/ a dist/SimpleWAMP-….zip
```

Výstup spouštěče je `launcher/App/bin/Release/net48/SimpleWAMP.exe` a `.exe.config`. Balík používá standardní názvy `apache2/bin/httpd.exe` a `mysql/bin/mariadbd.exe`. Skript ověřuje publikované SHA-256, úplnost PE závislostí a kompatibilitu VC++ runtime, kde je dostupné lokální PHP ověřuje šablony. `BUILD-INFO.txt` uvádí verze a hashe. Volitelný lokální `tests/test_linux.py dist/<složka-balíku>` potřebuje PHP, Apache, Linuxový bintar MariaDB rozbalený v `.cache/x/mariadb_linux/` a ověřuje sestavený balík bez spuštění Windows binárek.

Původní kompatibilní sestavení na Linuxu zůstává k dispozici; vyžaduje uživatelem dodaný archiv a není součástí nového balíku:

```sh
python3 build/build.py --usbw-zip 'USBWebserver v8.6.zip'
```

Linuxová CI sestavuje launcher a pouští testy. Workflow `windows-latest` je určeno pro nativní sestavení ZIPu, samotest, opakovaný start MariaDB, násilné ukončení spouštěče a souběh dvou kopií. Ověření diakritiky, motivů a DPI vyžaduje Windows; výsledky v R1 nejsou k dispozici.

Spouštěč je pod licencí [GPL-3.0](LICENSE); samostatně přibalené komponenty mají [vlastní licence a zdroje](THIRD-PARTY.md).
