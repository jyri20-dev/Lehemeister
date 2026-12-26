namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.16 (w1-config) ingliskeelsed tõlked: seadete pakett, vana paigalduse import, varukoopiad ja konfiguratsiooni uuendus
/// (SettingsPage „Server ja failid”, SettingsPackageDialog, ConfigUpgradeDialog, BackupRestoreDialog, MainWindow.ConfigLifecycle).
/// UiLanguage leiab väljad English2716* ja Prefixes2716* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2716Config = new(StringComparer.Ordinal)
    {
        // Seaded → Server ja failid → KONFIGURATSIOONIFAILID
        ["Seadete pakett ja varukoopiad"] = "Settings package and backups",
        ["Kogu seadistus (masinad, seaded, inimfaktor, kalibreering, tehnoloogiad …) ühe zip-failina teise arvutisse või uude paigaldusse. Import näitab enne eelvaadet, kontrollib failid ja teeb kogu ConfigData kaustast varukoopia. Paroole ega serveri võtit paketis ei ole."] =
            "The whole configuration (machines, settings, human factor, calibration, technologies …) as one zip file for another computer or a new installation. The import shows a preview first, validates the files and backs up the whole ConfigData folder. Passwords and the server key are never in the package.",
        ["Materjalid ja hinnad"] = "Materials and prices",
        ["materials.json: materjalide hinnad on ärisaladus – jäta välja, kui pakett läheb väljapoole firmat."] =
            "materials.json: material prices are a business secret – leave them out when the package leaves the company.",
        ["Tehnoloogiatabelid (TRUMPF/Bystronic, proprietaarne)"] = "Technology tables (TRUMPF/Bystronic, proprietary)",
        ["cutting_parameters.json (TruTops LTT), trutops_rules.json, ltt_lst.json, bysoft_par.json."] =
            "cutting_parameters.json (TruTops LTT), trutops_rules.json, ltt_lst.json, bysoft_par.json.",
        ["Ilma tehnoloogiatabeliteta on teises arvutis lõikeajad erinevad, kuni need tabelid seal olemas on."] =
            "Without the technology tables the cutting times on the other computer differ until the tables are available there.",
        ["clients.json (kliendiandmed), vaikimisi väljas."] = "clients.json (customer data), off by default.",
        ["📦 Ekspordi seadete pakett…"] = "📦 Export settings package…",
        ["Salvestab kogu seadistuse faili Calculaator_seaded_<arvuti>_<aeg>.zip (manifest ja kontrollsummad)."] =
            "Saves the whole configuration to Calculaator_seaded_<computer>_<time>.zip (manifest and checksums).",
        ["📦 Impordi seadete pakett…"] = "📦 Import settings package…",
        ["Näitab eelvaadet (uus / muutub / sama), kontrollib failid, teeb varukoopia ja asendab valitud failid korraga."] =
            "Shows a preview (new / changes / same), validates the files, makes a backup and replaces the selected files in one step.",
        ["Impordi vanast paigaldusest…"] = "Import from an old installation…",
        ["Vali vana paigalduse kaust (või selle ConfigData): seaded tuuakse üle ja konfiguratsiooni uuendus lisab uued võtmed."] =
            "Select the old installation folder (or its ConfigData): the settings are copied and the configuration upgrade adds the new keys.",
        ["Taasta varukoopiast…"] = "Restore from backup…",
        ["ConfigData varukoopiad (enne importi, uuendust ja taastamist; 20 viimast)."] =
            "ConfigData backups (before import, upgrade and restore; the last 20).",
        ["Käivita konfiguratsiooni uuendus uuesti"] = "Run the configuration upgrade again",
        ["Lisab tarnitud vaikefailidest puuduvad võtmed ja kirjed (sinu väärtusi üle ei kirjutata, enne varukoopia)."] =
            "Adds missing keys and entries from the shipped default files (your values are never overwritten; a backup is made first).",
        ["Serverirežiim: kliendid ja LTT lõikeparameetrid tulevad serverist – nende import muudab ainult kohalikku koopiat."] =
            "Server mode: customers and LTT cutting parameters come from the server – importing them only changes the local copy.",
        ["Eksporditud"] = "Exported", ["Imporditud"] = "Imported", ["Taastatud"] = "Restored",
        ["Uuendatud"] = "Upgraded", ["Kontrollitud"] = "Checked",
        ["Seadete pakett"] = "Settings package",

        // Impordi eelvaade (SettingsPackageDialog)
        ["Seadete import – eelvaade"] = "Settings import – preview",
        ["Vali failid, mida importida. Enne asendust tehakse kogu ConfigData kaustast varukoopia; vea korral taastatakse kõik failid. Vigast faili ei saa valida."] =
            "Select the files to import. The whole ConfigData folder is backed up before the replacement; on an error every file is restored. An invalid file cannot be selected.",
        ["Failid"] = "Files", ["Muutuvad"] = "Changed", ["Vali kõik failid, mis on uued või muutuvad"] = "Select every new or changed file",
        ["Mitte ühtegi"] = "None", ["Muudatused"] = "Changes", ["Impordi"] = "Import",
        ["Paketti ei saa importida:"] = "The package cannot be imported:",
        ["Seaded on vanemast versioonist: pärast importi lisab konfiguratsiooni uuendus uued võtmed (sinu väärtusi üle ei kirjutata); 2.7.15 või vanema paketi puhul pakub ta ka masinate lõikeaja profiili valikut."] =
            "The settings are from an older version: after the import the configuration upgrade adds the new keys (your values are never overwritten); for a package from 2.7.15 or older it also offers the cutting time profile per machine.",
        ["Selle arvuti Monitori API kasutaja ja parool jäävad alles (paketis saladusi ei ole)."] =
            "This computer's Monitor API user and password are kept (the package holds no secrets).",
        ["uus"] = "new", ["muutub"] = "changes", ["sama"] = "same",
        ["Importida pole midagi."] = "Nothing to import.",
        ["Muudatusi ei ole: kõik failid on samad."] = "No changes: every file is the same.",
        ["Eelvaade puudub."] = "No preview.",
        ["Allikas valimata"] = "No source selected",

        // Varukoopiad (BackupRestoreDialog)
        ["Taasta varukoopiast"] = "Restore from backup",
        ["Taastamine asendab ConfigData failid varukoopia seisuga (kõik või mitte midagi). Enne tehakse praegusest seisust uus varukoopia (pre-restore), nii et taastamist saab tagasi võtta."] =
            "Restoring replaces the ConfigData files with the backup (all or nothing). The current state is backed up first (pre-restore), so the restore can be undone.",
        ["Taasta valitud"] = "Restore selected",
        ["Varukoopiaid ei ole veel tehtud."] = "No backups have been made yet.",
        ["Kaust:"] = "Folder:",
        ["enne seadete importi"] = "before settings import", ["enne taastamist"] = "before restore", ["enne uuendust 2.7.16"] = "before the 2.7.16 upgrade",

        // Konfiguratsiooni uuendus (ConfigUpgradeDialog)
        ["Konfiguratsiooni uuendus 2.7.16"] = "Configuration upgrade 2.7.16",
        ["Seaded uuendati selle versiooni jaoks: lisati ainult puuduvad võtmed ja kirjed, sinu väärtused (tunnihinnad, kiirendused, käsitsemisajad, kalibreering) jäid alles. Vali iga masina lõikeaja profiil (profiilid tulid versioonis 2.7.16)."] =
            "The settings were upgraded for this version: only missing keys and entries were added, your values (hourly rates, accelerations, handling times, calibration) were kept. Choose the cutting time profile of each machine (the profiles came with version 2.7.16).",
        ["Taasta vana"] = "Restore old",
        ["Taastab seaded uuenduse-eelsest varukoopiast. Uuendust ei tehta käivitusel uuesti; Seadetes saab selle uuesti käivitada."] =
            "Restores the settings from the backup made before the upgrade. The upgrade is not repeated at startup; it can be run again in Settings.",
        ["Jäta praegu vahele"] = "Skip for now",
        ["Midagi ei muudeta; küsitakse järgmisel käivitusel uuesti."] = "Nothing is changed; you are asked again at the next start.",
        ["Rakenda"] = "Apply",
        ["Lõikeaja profiil masina kaupa"] = "Cutting time profile per machine",
        ["2.7.16 = masina enda programmeerimissüsteemi aeg (BySoft, TruTops Boost, TruTops V09). 2.7.15 = TruTops Calculate ühilduv: ajad täpselt nagu 2.7.15-s. Valikut saab hiljem muuta Seadetes."] =
            "2.7.16 = the time of the machine's own programming system (BySoft, TruTops Boost, TruTops V09). 2.7.15 = TruTops Calculate compatible: times exactly as in 2.7.15. The choice can be changed later in Settings.",
        ["Masina programmeerimissüsteemi aeg (2.7.16)"] = "Machine programming system time (2.7.16)",
        ["TruTops Calculate ühilduv (2.7.15)"] = "TruTops Calculate compatible (2.7.15)",
        ["Üldine lõikeaja allikas kirjutab masinate järjekorra üle – 2.7.16 mudelid ei rakendu"] =
            "The general cutting time source overrides the machine order – the 2.7.16 models do not apply",
        ["Sea üldiseks allikaks Automaatne (masina järjekord)"] = "Set the general source to Automatic (machine order)",
        ["Muudetakse ainult „Rakenda” vajutusel."] = "Changed only when you press Apply.",
        // Mõjutabel: mõõdetud suhted (laine 1 I8, lõppülevaatus 30.09.2026) – sama tabel MUUDATUSTE_LOGI 2.7.16 p 2.
        ["Mõju Monitori aegadele (mõõdetud)"] = "Effect on Monitor times (measured)",
        ["Uus / 2.7.15 aeg"] = "New / 2.7.15 time",
        ["0,56 (−44 %)"] = "0.56 (−44 %)", ["0,94 (−6 %)"] = "0.94 (−6 %)", ["0,79 (−21 %)"] = "0.79 (−21 %)", ["1,04 (+4 %)"] = "1.04 (+4 %)",
        ["0,82 (−18 %)"] = "0.82 (−18 %)", ["1,01 (+1 %)"] = "1.01 (+1 %)", ["1,00"] = "1.00",
        ["Laser 1, koos ltt_lst.json-iga"] = "Laser 1, with ltt_lst.json", ["Laser 1, ilma ltt_lst.json-ita"] = "Laser 1, without ltt_lst.json",
        ["must teras O2 +24 %; paksuse järgi ≤ 3 mm 0,58; 3–6 mm 0,42; 6–10 mm 0,55; 10–16 mm 0,70; üle 16 mm 1,31 (Jüri valim n 168; korpus 2025–26 0,50)"] =
            "mild steel O2 +24 %; by thickness ≤ 3 mm 0.58; 3–6 mm 0.42; 6–10 mm 0.55; 10–16 mm 0.70; over 16 mm 1.31 (Jüri's sample n 168; 2025–26 corpus 0.50)",
        ["detaili aeg ilma 52 s lehe konstandita (Jüri valim n 125; korpus 2025–26 0,87); masinaaeg koos lehega ≈ 1,18 (ei lähe Monitori)"] =
            "part time without the 52 s sheet constant (Jüri's sample n 125; 2025–26 corpus 0.87); machine time with the sheet ≈ 1.18 (not sent to Monitor)",
        ["paksuse järgi ≤ 3 mm 0,80; 3–6 mm 0,76; 6–10 mm 0,63 (Jüri valim n 250)"] = "by thickness ≤ 3 mm 0.80; 3–6 mm 0.76; 6–10 mm 0.63 (Jüri's sample n 250)",
        ["eeldab kohalikku LST-tabelit (ltt_lst.json); paksuse järgi ≤ 3 mm 0,81; 3–6 mm 0,72; 6–10 mm 1,00; 10–16 mm 1,42; üle 16 mm 1,08 (Jüri valim n 331)"] =
            "requires the local LST table (ltt_lst.json); by thickness ≤ 3 mm 0.81; 3–6 mm 0.72; 6–10 mm 1.00; 10–16 mm 1.42; over 16 mm 1.08 (Jüri's sample n 331)",
        ["madal kindlus: rpt TC44 kohatäide, kõik read „LTT kontrollimata” (viga TruTopsi suhtes 25,7 %)"] =
            "low confidence: rpt TC44 placeholder, every row „LTT unverified” (error against TruTops 25.7 %)",
        ["madal kindlus (ajalooline valim 2002–2013, rpt TC16 5 kW)"] = "low confidence (historical sample 2002–2013, rpt TC16 5 kW)",
        ["Profiil 2.7.15"] = "Profile 2.7.15", ["ajad täpselt nagu 2.7.15-s"] = "times exactly as in 2.7.15",
        ["Monitor arvutab hinna aegadest, seega muutub Monitori hind samas suhtes. Arvud on mõõdetud Jüri valimil ja LST/BySofti korpusel (30.09.2026); täpsemalt LOE_MIND ja MUUDATUSTE_LOGI."] =
            "Monitor derives the price from the times, so the Monitor price changes in the same ratio. The figures were measured on Jüri's sample and the LST/BySoft corpus (30.09.2026); details in LOE_MIND and MUUDATUSTE_LOGI.",
        ["Muudatused faili ja masina kaupa"] = "Changes by file and machine",
        ["Tundmatu masin (tarnitud failis pole): vaikimisi jääb praegune profiil; 2.7.16 valik kasutab üldreeglit (Bystronic → kalibreering ja PAR, muidu boost)."] =
            "Unknown machine (not in the shipped file): its current profile stays selected by default; the 2.7.16 choice uses the general rule (Bystronic → calibration and PAR, otherwise boost).",
        ["Masinaid ei leitud (machines.json puudub või on vigane)."] = "No machines found (machines.json is missing or invalid).",
        ["Muudatuste loend puudub."] = "No list of changes.",
        ["(puudus)"] = "(missing)", ["Versioon"] = "Version", ["Varukoopia:"] = "Backup:",
        ["Praegu on Seadetes üldine allikas:"] = "The general source in Settings is currently:",
        ["kõik masinad kasutavad seda, mitte oma järjekorda."] = "every machine uses it instead of its own order.",
        ["Tundmatu masin (uuendus jättis selle muutmata, koodi vaikeväärtused):"] = "Unknown machine (the upgrade left it unchanged, code defaults):",
        ["Profiile ei kirjutatud:"] = "The profiles were not written:",
        ["Uuenduse-eelset varukoopiat ei leitud."] = "No backup from before an upgrade was found.",
        ["Taastamine ebaõnnestus, seaded jäid muutmata:"] = "Restore failed, the settings are unchanged:",

        // Teated (MainWindow.ConfigLifecycle)
        ["Calculaator käivitati esimest korda uues kaustas.\n\nKas importida seaded vanast paigaldusest?\nVali vana paigalduse kaust (või selle ConfigData). Enne näed eelvaadet; sinu vanad väärtused jäävad alles."] =
            "Calculaator was started for the first time in a new folder.\n\nImport the settings from an old installation?\nSelect the old installation folder (or its ConfigData). You see a preview first; your old values are kept.",
        ["Seaded vanast paigaldusest"] = "Settings from an old installation",
        ["Konfiguratsiooni uuendus"] = "Configuration upgrade",
        ["ConfigDefaults kaust puudub – uuendust ei tehtud"] = "The ConfigDefaults folder is missing – no upgrade was made",
    };

    private static readonly (string Prefix, string Translation)[] Prefixes2716Config =
    {
        ("Vana paigalduse kaust: ", "Old installation folder: "),
        ("Pakett: ", "Package: "),
        ("Saladused (väärtusi ei näidata): ", "Secrets (values not shown): "),
        ("Import ebaõnnestus – kõik failid taastati ja seaded jäid muutmata.", "Import failed – every file was restored and the settings are unchanged."),
        ("Seadete import lõpetatud:", "Settings import completed:"),
        ("Taastada ConfigData varukoopiast ", "Restore ConfigData from backup "),
        ("Taastamine ebaõnnestus – seaded jäid muutmata.", "Restore failed – the settings are unchanged."),
        ("ConfigData taastatud:", "ConfigData restored:"),
        ("Konfiguratsiooni uuendus ebaõnnestus – seaded jäid muutmata.", "The configuration upgrade failed – the settings are unchanged."),
        ("Konfiguratsioon uuendatud:", "Configuration upgraded:"),
        ("Konfiguratsioon on ajakohane: puuduvaid võtmeid ega kirjeid ei ole.", "The configuration is up to date: no keys or entries are missing."),
        ("Taastada seaded uuenduse-eelsest varukoopiast?\n\nUuenduse lisatud võtmed eemalduvad ja lõikeajad on nagu enne uuendust. Uuendust käivitusel uuesti ei tehta; Seadetes saab selle uuesti käivitada.",
         "Restore the settings from the backup made before the upgrade?\n\nThe keys added by the upgrade are removed and the cutting times are as before the upgrade. The upgrade is not repeated at startup; it can be run again in Settings."),
        ("Seadete pakett salvestatud", "Settings package saved"),
    };
}
