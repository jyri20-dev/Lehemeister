namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.27 (testirühm): ingliskeelsed tõlked Jüri 2.7.22–2.7.26 ümbersõnastatud Seadete vahekaardi „Lõikeaeg ja inimfaktor”
/// (CutTimeHumanFactorTab) tekstidele. Jüri eemaldas siltidelt tehnilised nimed (nt „Rea kiirendusega materjalid (row_accel_materials)” →
/// „Rea kiirendusega materjalid”), kuid uusi tekste ei tõlgitud ega leidnud sõnastikust enam vana võtit; Ui.Smoke kontroll „every text has
/// an English translation” ebaõnnestus 57 tekstiga. Tõlked on vanade tõlgete põhjal (tehniline nimi eemaldatud), UiLanguage leiab selle välja
/// peegeldusega (väli English27*).
/// Ülevaatuse voor 1: lisatud täpsed kirjed kahele prefiksi järgi pooleldi tõlgitud tekstile (Imporditud…, Inimfaktor: …) ja Jüri 2.7.22–2.7.26
/// uutele navigeerimis-, veeru- ja tabelipäistele (Materjalifilter, Kalkulatsiooni kontroll, Veerud ▾, Alates mm, Läbistus s, Lõikepilu mm, Lõikealgus mm).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2727CutTimeTab = new(StringComparer.Ordinal)
    {
        ["Rea kiirendusega materjalid"] = "Row acceleration materials",
        ["KK tabel."] = "KK table.",
        ["Torke varuväärtus."] = "Pierce fallback.",
        ["LST-FAILID"] = "LST FILES",
        ["BySoft: PAR-kaustad, PAR-tabel, PAR-mudel ja kalibreering (masina kaupa)"] = "BySoft: PAR folders, PAR table, PAR model and calibration (per machine)",
        ["KAUSTAD"] = "FOLDERS",
        ["PAR-kaust"] = "PAR folder",
        ["Reeglistike kaust"] = "Rule set folder",
        ["PAR-vahemälu fail"] = "PAR cache file",
        ["PAR-TABEL"] = "PAR TABLE",
        ["PAR-MUDEL"] = "PAR MODEL",
        ["KALIBREERINGU KIHID"] = "CALIBRATION LAYERS",
        ["Lehe aeg sobitusel s"] = "Sheet time in the fit s",
        ["PAR-kihi täpsus"] = "PAR layer accuracy",
        ["INIMFAKTOR JA TÖÖ KOGUAEG: plokid 5–8 ja 10"] = "HUMAN FACTOR AND TOTAL JOB TIME: sections 5–8 and 10",
        ["Masina lisaaeg – seadistamine ja lehevahetus"] = "Additional machine time – setup and sheet change",
        ["Lehe tsükkel s lehe kohta"] = "Sheet cycle s per sheet",
        ["Detailidevaheline aeg s tüki kohta"] = "Time between parts s per piece",
        ["Paletivahetaja"] = "Pallet changer",
        ["Automaatne laadur – inimese lehe peale panemist ei arvestata"] = "Automatic loader – no human sheet loading is counted",
        ["Lehe tsükkel ka käsitsi laadimisel"] = "Sheet cycle also with manual loading",
        ["Inimfaktor – tegevused, tingimused ja masina režiim"] = "Human factor – activities, conditions and machine mode",
        ["1. Lehe otsimine laost ja ettevalmistus – min lehetüübi kohta"] = "1. Finding the sheet in stock and preparation – min per sheet type",
        ["2. Lehe ettevalmistus masina juures – min lehe kohta"] = "2. Sheet preparation at the machine – min per sheet",
        ["3. Lehe peale panemine – lehe klass"] = "3. Sheet loading – sheet class",
        ["4. Lehe mahavõtmine – lehe klass, mahavõtu viis"] = "4. Sheet unloading – sheet class, unload mode",
        ["5. Restvõre eemaldamine – lehe klass restvõre kaalu järgi"] = "5. Skeleton removal – sheet class by skeleton weight",
        ["6. Laua / lehe koristamine – paksuse järgi, min lehe kohta"] = "6. Table / sheet cleaning – by thickness, min per sheet",
        ["7. Detailide käsitsemine – detaili klass + lisaaeg s detaili kohta"] = "7. Part handling – part class + extra s per part",
        ["8. Mikrosildade murdmine – s mikrosilla kohta"] = "8. Breaking microjoints – s per microjoint",
        ["9. Tõsteabivahendi seadistus – min töö kohta, kui mõni detail on klassis lift"] = "9. Lifting aid setup – min per job when some part is in a lift class",
        ["10. Detailitüüpide sorteerimine – s detailitüübi kohta lehel"] = "10. Sorting part types – s per part type per sheet",
        ["Laua puhastus paksuse järgi: esimene rida, mille „kuni mm” ≥ paksus; viimasel real tühi = piiramatu."] = "Table cleaning by thickness: the first row whose „up to mm” ≥ thickness; an empty value on the last row = unlimited.",
        ["Süvapuhastus min"] = "Deep cleaning min",
        ["iga N lehe järel"] = "every N sheets",
        ["Kaaluklassid"] = "Weight classes",
        ["Lehtede hinnang enne nestingut"] = "Sheet estimate before nesting",
        ["Lehtede arv"] = "Sheet count",
        ["Üldine vaikeleht W×H"] = "General default sheet W×H",
        ["Mahtuvuse kontroll"] = "Fit check",
        ["Kasutus paksuse järgi: η % lehe pindalast, esimene rida mille „kuni mm” ≥ paksus."] = "Utilization by thickness: η % of the sheet area, the first row whose „up to mm” ≥ thickness.",
        ["MASINA VAIKELEHED: esimene rida mille „kuni mm” ≥ paksus"] = "MACHINE DEFAULT SHEETS: the first row whose „up to mm” ≥ thickness",
        ["Näidisarvutus"] = "Sample calculation",
        ["Väljundid, hind ja lõppkontroll"] = "Outputs, price and final check",
        ["VÄLJUNDID"] = "OUTPUTS",
        ["Töö koguaeg hinda"] = "Total job time into the price",
        ["HIND"] = "PRICE",
        ["Inimminutite tegur %"] = "Person minutes factor %",
        ["Blokeeriv aeg masina tunnihinnaga"] = "Blocking time at the machine hourly rate",
        ["Inimeste arv inimminutites"] = "Number of persons in person minutes",
        ["LÕPPKONTROLL"] = "FINAL CHECK",
        ["Näita ka:"] = "Also show:",
        ["Raske detaili klass"] = "Heavy part class",
        ["2.7.15 aeg võrdluseks"] = "2.7.15 time for comparison",
        ["Failinime mustrid."] = "Filename patterns.",
        ["Seadete pakett ja varukoopiad"] = "Settings package and backups",
        // Ülevaatuse voor 1: tekstid, mille eelmine tõlge oli ainult prefiksi (Imporditud / Inimfaktor: ) järgi pooleldi tõlgitud.
        ["Imporditud masina lõikeparameetrid"] = "Imported machine cutting parameters",
        ["Inimfaktor: töötaja tegevused, näiteks laadimine, mahalaadimine ja detailide sorteerimine. Inimminutid arvestavad ka inimeste arvu."] =
            "Human factor: worker activities, such as loading, unloading and sorting parts. Person minutes also take the number of people into account.",
        // Ülevaatuse voor 1: Jüri 2.7.22–2.7.26 uued navigeerimis-, veeru- ja tabelipäised, millel ei olnud mingit tõlget (Tehnoloogiate tabeli vanad päised olid
        // „Pierce s”, „Kerf mm”, „Lead-in mm”; „Kuni mm” on UiLanguage.Settings2716.cs-is).
        ["Materjalifilter"] = "Material filter",
        ["Kalkulatsiooni kontroll"] = "Calculation check",
        ["Veerud ▾"] = "Columns ▾",
        ["Alates mm"] = "From mm",
        ["Läbistus s"] = "Pierce s",
        ["Lõikepilu mm"] = "Kerf mm",
        ["Lõikealgus mm"] = "Lead-in mm",
    };
}
