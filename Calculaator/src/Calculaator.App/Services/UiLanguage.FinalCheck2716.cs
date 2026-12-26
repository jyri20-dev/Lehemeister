namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.16 (w2-check-ui) ingliskeelsed tõlked: nupp „✔ Arvuta”, menüü „Töö → Lõppkontroll…”, lõppkontrolli aken (FinalCheckWindow:
/// päis, tabelid, kontrollid, nupud, vihjed). UiLanguage leiab väljad English2716* ja Prefixes2716* peegeldusega (UiLanguage.cs lõpp).
/// Reeglite teated (H1–H24) tulevad Core'ist kahes keeles (FinalCheckIssue.TextFor).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2716FinalCheck = new(StringComparer.Ordinal)
    {
        // Kalkulatsiooni tööriistariba ja menüü
        ["✔ Arvuta"] = "✔ Calculate",
        ["Arvuta kõik read ümber ja ava lõppkontroll (materjal, paksus, masin, ajad)."] =
            "Recalculate every row and open the final check (material, thickness, machine, times).",
        ["_Töö"] = "_Job",
        ["Lõppkontroll..."] = "Final check...",
        ["Ava lõppkontroll (materjal, paksus, masin, ajad, kontrollid H1–H24) ilma arvutamata."] =
            "Open the final check (material, thickness, machine, times, checks H1–H24) without recalculating.",

        // Aken: päis
        ["Lõppkontroll"] = "Final check",
        ["✔ Lõppkontroll enne arvutust"] = "✔ Final check before the result",
        ["✔ Lõppkontroll"] = "✔ Final check",
        ["Kontrolli materjal ja paksus enne lõpptulemust. Viga blokeerib kinnituse, hoiatus nõuab linnukest „Olen kontrollinud”, info on teadmiseks."] =
            "Check the material and thickness before the final result. An error blocks the confirmation, a warning needs the \"I have checked\" tick, info is for information only.",
        ["Klient"] = "Customer", ["Masin"] = "Machine", ["Gaas"] = "Gas", ["Profiil"] = "Profile", ["Allikad"] = "Sources",
        ["üldine allikas"] = "general source", ["automaatne"] = "automatic",
        ["Valitud materjal"] = "Selected material", ["Valitud paksus"] = "Selected thickness",

        // Tabel 1
        ["1. MATERJAL JA PAKSUS"] = "1. MATERIAL AND THICKNESS",
        ["Kalkulatsioonis ei ole ridu."] = "The calculation has no rows.",
        ["Materjal"] = "Material", ["Paksus"] = "Thickness", ["Ridade paksus"] = "Row thickness", ["Ridu"] = "Rows", ["Detaile"] = "Parts",
        ["Lehti"] = "Sheets", ["LTT tabel / PAR / kiht, v_GK"] = "LTT table / PAR / layer, v_GK", ["Allikate jaotus"] = "Source split",
        ["Rühma paksus erineb valitud paksusest"] = "The group thickness differs from the selected thickness",
        ["Rühma paksus = valitud paksus"] = "Group thickness = selected thickness",

        // Tabel 2
        ["2. KOGUAJA JAOTUS"] = "2. TOTAL TIME BREAKDOWN",
        ["Koguaega ei saa arvutada: masin valimata või arvutatavaid ridu pole."] = "The total time cannot be computed: no machine selected or no computable rows.",
        ["Tegevus"] = "Activity", ["min"] = "min", ["Märkus"] = "Note",
        ["Masina lõikeaeg"] = "Machine cutting time",
        ["lõikeaeg + lehe tsükkel + detailidevaheline aeg + seadistus"] = "cutting time + sheet cycle + time between parts + setup",
        ["Lehe otsimine ja ettevalmistus"] = "Sheet search and preparation",
        ["Lehe peale panemine"] = "Sheet loading",
        ["Lehe mahavõtt"] = "Sheet unloading",
        ["Restvõre eemaldamine"] = "Skeleton removal",
        ["Laua ja lehe koristamine"] = "Table and sheet cleaning",
        ["Detailide käsitsemine (sh abivahend)"] = "Part handling (incl. lifting aid)",
        ["detailid korjatakse paletilt, aeg on ridadel Detailide käsitsemine ja Restvõre"] = "parts are picked from the pallet; the time is in the Part handling and Skeleton rows",
        // JobTime / HumanFactorModel märkused (Core annab need ainult eesti keeles)
        ["väljas"] = "off",
        ["laadimine automaatne, aeg masinaajas"] = "automatic loading, time in the machine time",
        ["paletivahetaja teadmata: käsitsi laadimine"] = "pallet changer unknown: manual loading",
        ["paletivahetajat pole: käsitsi laadimine"] = "no pallet changer: manual loading",
        ["legacy: paletivahetus on 2.7.15 inimfaktoris (pallet_change_min), topelt ei arvestata"] = "legacy: the pallet change is in the 2.7.15 human factor (pallet_change_min), not counted twice",
        ["human_factor.json laadimata (2.7.15)"] = "human_factor.json not loaded (2.7.15)",
        ["Inimfaktor"] = "Human factor", ["2.7.15 mudel (masina käsitsemisajad)"] = "2.7.15 model (machine handling times)",
        ["Koguaeg"] = "Total time", ["masinaaeg"] = "machine time", ["inimfaktor"] = "human factor", ["läbilaskeaeg"] = "throughput time",
        ["ajad kinnitamata (hinnang)"] = "times unconfirmed (estimate)",
        ["lehtede arv hinnanguline"] = "sheet count estimated", ["Lehti nestist"] = "Sheets from the nest",
        ["Profiil 2.7.15: lõikeajad täpselt nagu 2.7.15-s."] = "Profile 2.7.15: cutting times exactly as in 2.7.15.",
        ["2.7.15 aeg / uus aeg: võrdlust pole (read arvutamata)."] = "2.7.15 time / new time: no comparison (rows not computed).",
        ["2.7.15 aeg / uus aeg"] = "2.7.15 time / new time", ["rida"] = "rows",
        ["Lõikeaeg arvutati uue mudeliga ümber"] = "The cutting time was recalculated with the new model",
        ["vana"] = "old", ["uus"] = "new", ["fail salvestatud enne 2.7.16"] = "file saved before 2.7.16", ["faili mudel"] = "file model",

        // Tabel 3
        ["3. KONTROLLID"] = "3. CHECKS",
        ["Kõik kontrollid on korras."] = "Every check passed.",
        ["VIGA"] = "ERROR", ["HOIATUS"] = "WARNING", ["INFO"] = "INFO",
        ["Olen kontrollinud"] = "I have checked",
        ["Hoiatus nõuab linnukest enne kinnitamist."] = "A warning needs the tick before confirming.",
        ["blokeerib kinnituse"] = "blocks the confirmation",

        // Nupud ja olek
        ["Ära näita selle projekti puhul, kuni materjal, paksus või masin muutub"] = "Do not show for this project until the material, thickness or machine changes",
        ["Vaigistab akna sama masina, materjali ja paksuse korral. Vead avavad akna alati; režiimis „alati” pole sellel mõju."] =
            "Silences the window for the same machine, material and thickness. Errors always open the window; in the \"always\" mode this has no effect.",
        ["Kirjuta üle põhjendusega…"] = "Override with a reason…",
        ["Ainult blokeeriva impordivea (H9) korral: küsib põhjuse ja logib selle."] = "Only for a blocking import error (H9): asks for the reason and logs it.",
        ["Tagasi"] = "Back", ["Esc – tagasi kalkulatsiooni parandama."] = "Esc – back to the calculation to fix it.",
        ["Kinnita"] = "Confirm",
        ["Enter – kinnita ja jätka. Lubatud, kui vigu pole ja kõik hoiatused on linnukesega kontrollitud."] =
            "Enter – confirm and continue. Enabled when there are no errors and every warning is ticked as checked.",
        ["Kinnita põhjendusega"] = "Confirm with the reason",
        ["Blokeeriva impordivea ülekirjutamine: kirjuta põhjus (läheb logisse). Detaili kuju, lõikepikkus või ühik ei ole usaldusväärne."] =
            "Overriding a blocking import error: write the reason (it is logged). The part's shape, cut length or units are not reliable.",
        ["Põhjendus, miks blokeeritud impordiridadega jätkatakse (nt joonis kontrollitud käsitsi)."] =
            "The reason for continuing with blocked import rows (e.g. the drawing was checked by hand).",
        ["Blokeeriv impordiviga: paranda detail või kirjuta üle põhjendusega."] = "Blocking import error: fix the part or override with a reason.",
        ["Vead blokeerivad kinnituse: mine tagasi ja paranda."] = "Errors block the confirmation: go back and fix them.",
        ["Märgi kõik hoiatused linnukesega „Olen kontrollinud”."] = "Tick every warning as \"I have checked\".",
        ["Kirjuta põhjendus (vähemalt 3 märki)."] = "Write the reason (at least 3 characters).",
    };

    private static readonly (string Prefix, string Translation)[] Prefixes2716FinalCheck =
    {
        ("Lõppkontroll avatud", "Final check opened"),
        ("Lõppkontroll kinnitatud", "Final check confirmed"),
    };
}
