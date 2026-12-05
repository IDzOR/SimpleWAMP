# Ruční ověření SimpleWAMP na Windows (R2)

Testujte v čisté kopii balíku, ne ve složce se svými weby nebo databází. Dole je tabulka: ke každému kroku napište **PASS** (funguje), **FAIL** (nefunguje) nebo **N/A** (např. nemáte druhý monitor). K chybě připište, co se stalo, a přiložte snímek nebo log. Hotovou tabulku zkopírujte do odpovědi.

## 0. Stažení, rozbalení a snímky

1. Otevřete [SimpleWAMP – GitHub Actions](https://github.com/IDzOR/SimpleWAMP/actions). Vlevo zvolte **Windows package and launcher integration**, otevřete zelený běh pro ověřovanou větev a revizi (zapište číslo běhu a krátký identifikátor commitu). Sjeďte dolů do **Artifacts** a klikněte na **SimpleWAMP-Windows**. Pokud GitHub vyžádá přihlášení, přihlaste se běžným účtem. Je-li artefakt po platnosti, požádejte o nový běh; nepoužívejte ZIP z jiné revize.
2. V Průzkumníku klikněte pravým tlačítkem na stažený `SimpleWAMP-Windows.zip` a zvolte **Extrahovat vše**. Uvnitř rozbaleného artefaktu najděte `SimpleWAMP-CI.zip` (může být v podsložce `dist`). Zkopírujte tento **vnitřní ZIP**, nikoli celý artefakt, přímo do složky **Stažené soubory**.
3. V nabídce Start otevřete **PowerShell** (bez oprávnění správce). Vložte následující blok a stiskněte Enter. Pokud máte přesměrovanou složku Stažené soubory, upravte v prvním řádku cestu k ZIPu. Použijte novou zapisovatelnou cestu s mezerami, ale bez diakritiky, pro `$work`; uvedenou cestu případně nahraďte jinou. Po dalším otevření PowerShellu znovu nastavte proměnné prvními čtyřmi řádky, ne znovu rozbalením.

   ```powershell
   $zip = Join-Path $HOME 'Downloads\SimpleWAMP-CI.zip'
   $work = Join-Path $env:PUBLIC 'Documents\SimpleWAMP R2 test'
   $main = Join-Path $work 'SimpleWAMP-CI'
   $accented = Join-Path $work 'Složka Čeština\SimpleWAMP-CI'
   if (!(Test-Path -LiteralPath $zip -PathType Leaf)) { throw "ZIP nenalezen: $zip" }
   if (Test-Path -LiteralPath $work) { throw "Zvolte novou testovací složku: $work" }
   Expand-Archive -LiteralPath $zip -DestinationPath $work
   Expand-Archive -LiteralPath $zip -DestinationPath (Split-Path $accented)
   Invoke-Item -LiteralPath $main
   ```

4. Verzi Windows zjistíte přes **Win+R**, `winver`, Enter. Při pořizování snímku stiskněte **Win+Shift+S**, zvolte obdélníkový výřez a označte okno včetně titulku (nebo oblast s ikonou traye). Klikněte na oznámení nástroje Výstřižky a uložte pomocí **Ctrl+S** jako PNG. Nesnímejte hesla ani svá citlivá data. Snímky `ui-screenshots` z CI mají jen simulované DPI a tyto ruční snímky nenahrazují.
5. Před prvním spuštěním zavřete jiné kopie SimpleWAMP přes **Ukončit** v oznamovací oblasti, aby si nekonkurovaly porty. Není-li ikona vidět, u hodin klikněte na šipku **Zobrazit skryté ikony**. Kdykoli návod říká balík ukončit, použijte pravé tlačítko na ikoně a **Ukončit** (křížek okno standardně pouze skryje).

## 1. První spuštění a cesty s mezerami / diakritikou (AC-9)

1. V hlavní složce spusťte `SimpleWAMP.exe` dvojklikem. Na Windows s českým **jazykem zobrazení** má být bez změny nastavení první stránka **Obecné** a menu traye česky. Na nečeských Windows označte tento krok N/A. Jazyk zobrazení je vidět v **Nastavení Windows → Čas a jazyk → Jazyk a oblast** (Windows 10: **Jazyk**).
2. Počkejte, až oba řádky zezelenají. Klikněte na **Otevřít localhost** a zkontrolujte, že stránka ukazuje `PHP Version` s číslem verze. Klikněte na **phpMyAdmin** a přihlaste se jako `root` s výchozím heslem `usbw`. Potom balík ukončete.
3. Otevřete druhou kopii příkazem `Invoke-Item -LiteralPath $accented` a zopakujte předchozí krok. Pokud komponenta nenastartuje, vyfoťte hlášku jako `ac9-unicode.png`: má jmenovat komponentu a doporučit cestu bez diakritiky. K výsledku napište buď „obě služby, PHP i přihlášení fungují“, nebo která komponenta selhala a zda se ukázala očekávaná hláška. Chyba bez této rady nebo pád spouštěče je FAIL. Pro porovnání lze ze stejného běhu Actions stáhnout `ac9-path-result`. Druhou kopii ukončete a další kroky dělejte v hlavní kopii.

## 2. Obsazený port (AC-6)

1. V hlavní kopii v **Obecné** zastavte Apache. V **Nastavení** ověřte jeho port (výchozí 8080); upravte `8080` v příkazu jen tehdy, je-li jiný. V PowerShellu nechte otevřené toto okno:

   ```powershell
   $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 8080)
   $listener.Start()
   Get-Process -Id $PID | Select-Object ProcessName, Id
   ```

2. V **Obecné** klikněte na **Spustit** u Apache. Musí zůstat zastavený a dialog musí uvést port, název procesu (`powershell.exe` nebo `pwsh.exe`) a stejný PID, jaký vypsal příkaz. Uložte `ac6-occupied-port.png`.
3. V PowerShellu zadejte `$listener.Stop()` (nebo okno zavřete) a zopakujte start Apache. Tentokrát má fungovat localhost.

## 3. Motivy a skutečné měřítko (AC-10)

1. Na ploše Windows klikněte pravým tlačítkem a vyberte **Nastavení zobrazení**. Vyberte monitor, na kterém testujete. Ve Windows 11 najděte **Měřítko a rozložení → Měřítko**; ve Windows 10 **Měřítko a rozložení → Změnit velikost textu, aplikací a dalších položek**. Použijte běžné volby **100 %**, **150 %**, **200 %**, ne vlastní měřítko. Pokud Windows vyžadují odhlášení, nejdřív uložte rozdělanou práci. Na konci obnovte původní hodnotu.
2. V SimpleWAMP zvolte **Nastavení → Motiv → Světlý → Uložit** a aplikaci ukončete. Na každé z hodnot **100 %, 150 %, 200 %** proveďte všechny čtyři následující kroky. Měřítko nastavujte mezi cykly, když je SimpleWAMP ukončený:
   1. **Čerstvý start světlého motivu:** spusťte EXE a před jakýmkoli kliknutím na **Uložit** vyfoťte stránky **Obecné, Nastavení, O programu**. Příklad názvu: `nastaveni-light-150-start.png`.
   2. **Bez ukončení změňte motiv na Tmavý a klikněte Uložit:** počkejte na dokončení a vyfoťte stejné tři stránky, např. `nastaveni-dark-150-save.png`.
   3. **Čerstvý start tmavého motivu:** zvolte **Ukončit**, znovu spusťte EXE a před **Uložit** vyfoťte všechny tři stránky, např. `nastaveni-dark-150-start.png`.
   4. **Bez ukončení změňte motiv na Světlý a klikněte Uložit:** vyfoťte všechny tři stránky, např. `nastaveni-light-150-save.png`. Aplikaci pak ukončete.
3. Na každém snímku zkontrolujte čitelnost, kontrast, kontrolky, kompletní nápisy a pole, ostré logo a správnou barvu titulku. Ve 150/200 % zkontrolujte také ostrost malé ikony v oznamovací oblasti (i pod šipkou skrytých ikon); přiložte dva snímky, např. `tray-150.png` a `tray-200.png`. Je-li okno na menší obrazovce omezené, musí jít v **Nastavení** doscrollovat až k **Uložit**. Máte-li dva monitory s různým měřítkem, přetáhněte okno mezi nimi a ověřte přepočet velikosti, klikatelnost a vzhled seznamů.
4. Zvolte **Motiv → Podle systému → Uložit**. Bez ukončení SimpleWAMP přepněte režim aplikací ve Windows (**Nastavení → Přizpůsobení → Barvy**; případně nejdřív vyberte **Vlastní**). Klientská plocha i titulek mají změnit barvu. Vraťte původní režim. V aplikaci přepněte češtinu na angličtinu a zpět přes **Uložit** a zkontrolujte i menu traye. **O programu** uvádí verze, odkaz na GitHub a GPL-3.0.

## 4. Tray, zavírání a ukončení relace

1. Pravým tlačítkem na ikonu ověřte příkazy **Otevřít localhost, phpMyAdmin, Složka root, Spustit vše, Zastavit vše, Zobrazit, Ukončit**. Vyzkoušejte první tři. Při startu/stopu je ikona žlutá (krátce), při obou běžících službách zelená, při zastavené alespoň jedné červená.
2. Se zapnutým **Zavírat do traye** a oběma běžícími službami klikněte na křížek. Okno má zmizet, localhost zůstává dostupný. Vyzkoušejte **Zobrazit**, po dalším skrytí dvojklik na ikonu a po dalším skrytí druhé spuštění stejného EXE. Vždy se má vrátit původní okno, ne vzniknout druhý spouštěč nebo změnit PID serverů. Pro porovnání PID můžete před a po použít tento příkaz:

   ```powershell
   Get-CimInstance Win32_Process -Filter "Name='SimpleWAMP.exe' OR Name='httpd.exe' OR Name='mariadbd.exe'" |
     Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($main + '\', [StringComparison]::OrdinalIgnoreCase) } |
     Select-Object Name, ProcessId
   ```

3. Zapněte **Spouštět minimalizovaně do traye**, uložte a ověřte z čerstvého startu: okno se neotevře, ikona se objeví a dvojklik okno zobrazí. Potom tuto volbu vraťte. Při kliknutí na **Ukončit** má po zastavení služeb zmizet launcher i ikona. Ikonu hledejte i pod šipkou skrytých ikon: pokud zůstane až do přejetí myší, je to **FAIL** („ghost“ ikona). Ukončení ověřte příkazem výše (žádný výstup) a zápisem `Shutdown complete` v `mysql\data\mysql_error.log`. Vypněte **Zavírat do traye** a zopakujte ukončení křížkem.
4. Tento krok nechte až po ostatních testech. Běžným způsobem se odhlaste, případně vypněte Windows, když běží obě služby **testovací kopie**. Nejprve uložte práci ve všech ostatních aplikacích. Windows nemají zůstat viset kvůli SimpleWAMP. Po přihlášení si před dalším spuštěním SimpleWAMP poznamenejte konec logu; po dalším spuštění a zezelenání MariaDB zkontrolujte, zda se neobjevilo nové `Starting crash recovery`. Zapište, zda šlo o odhlášení nebo vypnutí, zda proběhl `Shutdown complete` a zda se objevil crash recovery. Jde o zaznamenání skutečného chování; případný problém s vypnutím Windows je známý otevřený bod pro R3.

   ```powershell
   Get-Content -LiteralPath "$main\mysql\data\mysql_error.log" -Tail 30
   ```

## 5. Uložení a logy

1. Zkuste uložit shodné porty a potom port mimo rozsah (např. `65536`). Musí přijít srozumitelná chyba a hodnoty v `settings\simplewamp.ini` ani v konfiguracích se nesmí změnit. Po testu obnovte původní hodnoty.
2. Vytvořte ve složce balíku nový kořen se zkušební stránkou a připravte i adresář mimo balík:

   ```powershell
   New-Item -ItemType Directory -Force -Path "$main\test-web", "$work\mimo-balik" | Out-Null
   Set-Content -LiteralPath "$main\test-web\index.html" -Value 'SimpleWAMP: test noveho korene'
   Get-Content -LiteralPath "$main\settings\simplewamp.ini"
   ```

   Přes **Procházet…** nastavte nejprve `mimo-balik`, uložte a posledním příkazem ověřte, že `root_directory=` obsahuje úplnou cestu. Pak nechte běžet **jen Apache**, vyberte `test-web` a uložte: INI obsahuje `root_directory={path}/test-web`, Apache načte nový obsah (`ap<PID>_restart` v logu spouštěče), MySQL zůstane vypnutý. Pokud se ukazuje stará stránka, obnovte ji v prohlížeči pomocí **Ctrl+F5**.
3. S běžícím Apache změňte jeho port například na `8081` (pokud je volný), uložte a ověřte, že **Otevřít localhost** otevře nový port a že starý port už balík neobsluhuje. Zastavte Apache, spusťte **jen MySQL**, změňte jeho port například na `3308` (pokud je volný) a uložte. MariaDB se ladně vypne a znovu běží na novém portu, Apache zůstane vypnutý. Obnovení služeb po uložení ověřte také s oběma běžícími a s oběma zastavenými (po uložení se žádná nespustí). Obnovte původní porty a kořen `root`.
4. V **Obecné → Logy** projděte chybový a přístupový log Apache, PHP error, MariaDB error, oba konzolové logy a log SimpleWAMP. Otevře se výchozí editor nebo informativní hláška, pokud daný soubor ještě nevznikl.

## 6. Nezapisovatelná kopie

1. Ukončete SimpleWAMP. Následující blok v PowerShellu vytvoří samostatnou kopii z původního ZIPu a odebere právo zápisu jen vašemu účtu a jen v této kopii. Použijte stejnou relaci PowerShellu jako v kroku 0, případně znovu nastavte `$zip` a `$work`. Nepoužívejte složku vlastního projektu; je potřeba disk NTFS. Pokud příkaz `icacls` skončí chybou, označte krok N/A a nepokračujte spuštěním.

   ```powershell
   $lockedBase = Join-Path $work 'Bez zapisu'
   $locked = Join-Path $lockedBase 'SimpleWAMP-CI'
   if (Test-Path -LiteralPath $lockedBase) { throw "Testovaci slozka uz existuje: $lockedBase" }
   Expand-Archive -LiteralPath $zip -DestinationPath $lockedBase
   $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
   icacls.exe $locked /deny "*${sid}:(OI)(CI)W" /T
   if ($LASTEXITCODE -ne 0) { throw 'Nepodarilo se nastavit zakaz zapisu.' }
   ```

2. Ověřte zákaz: `New-Item -ItemType File -Path "$locked\zapis-test.txt"` musí skončit hláškou o odepřeném přístupu. Jinak nejde o nezapisovatelnou kopii a test označte N/A. Spusťte `Start-Process -FilePath "$locked\SimpleWAMP.exe"`. Místo neošetřeného pádu čekejte srozumitelnou hlášku se souborem/umístěním a radou ohledně zápisu/oprávnění. Pořiďte snímek `bez-zapisu.png` a zavřete dialog.
3. Pro úklid nejdřív zrušte zákaz zápisu: `icacls.exe $locked /remove:d "*$sid" /T`. Otevřete `Invoke-Item -LiteralPath $lockedBase`, vraťte se o složku výš a smažte jen **Bez zapisu**.

## Výsledky k vložení do odpovědi

- Běh Actions / commit:
- Verze Windows / jazyk zobrazení:
- Monitor(y) / měřítko / přílohy:

| Krok | PASS / FAIL / N/A | Poznámka nebo název snímku/logu |
|---|---|---|
| 1.1 První start na českých Windows | | |
| 1.2 Cesta s mezerami: localhost, PHP a DB | | |
| 1.3 Cesta s diakritikou: výsledek nebo hláška F-9 | | |
| 2 Obsazený port: název procesu, PID a následný start | | |
| 3.2 100 % – čerstvý start (světlý i tmavý) | | |
| 3.2 100 % – po Uložit (světlý i tmavý) | | |
| 3.2 150 % – čerstvý start (světlý i tmavý) | | |
| 3.2 150 % – po Uložit (světlý i tmavý) | | |
| 3.2 200 % – čerstvý start (světlý i tmavý) | | |
| 3.2 200 % – po Uložit (světlý i tmavý) | | |
| 3.3 Ostrá ikona traye při 150/200 % | | |
| 3.3 Přesun mezi monitory | | |
| 3.4 Systémový motiv, jazyky a O programu | | |
| 4.1 Příkazy a barvy ikony traye | | |
| 4.2 Křížek, Zobrazit, dvojklik a druhé spuštění | | |
| 4.3 Start do traye, Ukončit bez zbylé ikony, vypnutí křížkem | | |
| 4.4 Odhlášení nebo vypnutí s běžícími servery | | |
| 5.1 Zamítnutí chybných portů při uložení | | |
| 5.2 Uložení kořene, restart jen Apache | | |
| 5.3 Změna portů a obnova jen běžících služeb | | |
| 5.4 Otevření logů | | |
| 6 Nezapisovatelná kopie: srozumitelná hláška | | |
