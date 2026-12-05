# Ruční ověření SimpleWAMP na Windows (R2)

Použijte čerstvý ZIP z běhu `windows-latest` pro ověřovanou revizi. Rozbalte ho do zapisovatelné složky s mezerou, zapište revizi, verzi Windows a DPI monitorů. Pro každou položku poznamenejte PASS/FAIL a případně přiložte logy. Snímky bez hesel uložte do `runs/R2/manual/` (mimo git), nebo je přiložte k reportu. Snímky `ui-screenshots` z CI jsou jen klientská plocha při simulovaném DPI, nenahrazují tento test.

## AC-6: obsazený port

1. V **Nastavení** vypněte automatický start, zastavte Apache a spusťte třeba níže uvedený posluchač v PowerShellu. Použijte port nastavený pro Apache.
   ```powershell
   $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 8080)
   $listener.Start()
   Get-Process -Id $PID
   ```
2. V **Obecné** stiskněte **Spustit** u Apache. Musí zůstat zastavený; hláška obsahuje číslo portu, PID a jméno procesu PowerShellu. Uložte `ac6-occupied-port.png`.
3. V PowerShellu dejte `$listener.Stop()` a zopakujte start. Apache běží, localhost vrací stránku balíku. Lze opakovat i pro MySQL na jeho portu.

## AC-9: cesty

1. Zkopírujte čistý balík do složky `C:\WAMP test\` a spusťte. Očekává se funkční localhost, PHP a přihlášení do phpMyAdminu.
2. Zopakujte ze složky `C:\WAMP test\Složka Čeština\`. Zaznamenejte, které komponenty fungují. Pokud komponenta při startu selže, očekává se hláška se jménem a doporučením použít cestu bez diakritiky. Přiložte `ac9-unicode.png` a příslušné logy; porovnejte s `ac9-path-result` z CI. Žádné tvrzení o diakritice nepřenášejte na jiné verze komponent bez ověření.

## AC-10: motivy a skutečné DPI

1. Ve Windows nastavte měřítko 100 %. Zapněte světlý motiv a uložte. Vyfoťte všechny stránky včetně titulku: `general-light-100.png`, `settings-light-100.png`, `about-light-100.png`. Udělejte totéž pro tmavý motiv. Očekávejte čitelné popisky, kontrast, stavové kontrolky, neuseknutá pole a tmavý titulek.
2. Zopakujte při 150 % a 200 % (přípony `-150.png`, `-200.png`). Máte-li dva monitory s různým DPI, přetáhněte okno mezi nimi a ověřte přepočet velikostí, klikatelnost a vzhled seznamů. Na menší obrazovce má být možné stránku nastavení posunout dolů.
3. V nastavení vyberte **Podle systému**, uložte, změňte režim aplikací ve Windows. Obě části aplikace (klientská plocha a titulek) se řídí systémovým motivem. Přepněte češtinu a angličtinu a zkontrolujte i menu traye. **O programu** uvádí verze, odkaz na GitHub a GPL-3.0.

## Tray a ukládání

- V trayi otevřete nabídku: localhost, phpMyAdmin, kořenová složka, Spustit vše, Zastavit vše, Zobrazit, Ukončit. Sledujte žlutou při startu/stopu, zelenou při obou běžících a červenou při zastavené alespoň jedné službě. Ověřte dvojklik i **Zobrazit**.
- Se zapnutým **Zavírat do traye** klikněte na křížek; okno zmizí, servery zůstanou běžet. Podruhé spusťte stejné EXE: zobrazí se původní okno, nezmění se PID serverů. Se zapnutým **Spouštět minimalizovaně do traye** totéž ověřte z čerstvého startu. **Ukončit** ukončí launcher i servery; v logu uvidíte ladné vypnutí. Po vypnutí **Zavírat do traye** se tak musí chovat i křížek.
- Zkuste uložit shodné porty a port mimo rozsah; zobrazí se chyba, `settings/simplewamp.ini` ani konfigurace se nezmění. Vyberte adresář uvnitř balíku: INI obsahuje `{path}/…`; adresář mimo balík zůstane absolutní.
- Nechte běžet jen Apache, změňte kořen webu a uložte. Nový obsah se podává po Apache restartu (`ap<PID>_restart` v logu), MySQL zůstane zastavený. Po změně portu Apache ověřte, že původní port neposlouchá a nový funguje po úplném restartu.
- Nechte běžet jen MySQL, změňte jeho port a uložte. MariaDB se ladně vypne a nastartuje na novém portu; Apache zůstane zastavený. Pak test s oběma běžícími; obě služby se po uložení obnoví. S oběma zastavenými uložení žádnou nespouští.
- Otevřete **Logy** a zkontrolujte Apache error/access, PHP error, MariaDB error, oba konzolové logy a log spouštěče. Pokud soubor ještě nevznikl, zobrazí se informační hláška. Pro nezapisovatelnou kopii balíku ověřte jasné upozornění na umístění/oprávnění namísto neošetřeného pádu.
