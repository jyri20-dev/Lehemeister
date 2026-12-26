namespace FinestSteelCalculator.App.Wpf.Services;

public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2727Review = new(StringComparer.Ordinal)
    {
        ["Kuidas töö aeg kujuneb?"] = "How is the job time calculated?",
        ["Lõikeaeg: masina lõikamine ja läbistused. Andmeallikas määrab kiirused ja läbistusajad."] = "Cutting time: machine cutting and piercing. The data source determines cutting speeds and piercing times.",
        ["Masina lisaaeg: masina seadistamine, lehevahetus ja muud masina tööga seotud lisad."] = "Additional machine time: setup, sheet changes and other machine operations.",
        ["Vali esmalt masin. Ava allpool ainult see plokk, mida soovid muuta; näidisarvutus selgitab ajajaotust."] = "Select a machine first. Open the section you want to change; the example calculation explains the time breakdown.",
        ["MASIN, MILLE AEGU MUUDAD"] = "MACHINE WHOSE TIMES YOU ARE EDITING",
        ["Allikate järjekord, masina lisaaeg ja masina erandid käivad valitud masina kohta. Tegevuste baasajad ja kaaluklassid on ühised."] = "Source order, additional machine time and machine exceptions apply to the selected machine. Base operation times and weight classes are shared.",
        ["Lõikeaja allikas ja profiil"] = "Cutting time source and profile",
        ["Üldine allikas"] = "General source",
        ["Varasemate lõiketööde järgi kalibreeritud aeg"] = "Time calibrated from previous cutting jobs",
        ["Masina järjekord"] = "Machine source order",
        ["Ülemine allikas on eelistatud. Kui sealt sobivat masina, materjali ja paksuse rida ei leita, proovitakse järgmist. Tehnoloogiareeglid on viimane varuallikas."] = "The first source is preferred. If it has no matching machine, material and thickness row, the next source is tried. Technology rules are the final fallback.",
        ["Lõikeaja profiil"] = "Cutting time profile",
        ["Madala täpsuse lävi %"] = "Low accuracy threshold %",
        ["Masina lõikemudeli täpsemad parameetrid"] = "Detailed machine cutting model parameters",
        ["Vaikegaas"] = "Default gas",
        ["Objektiiv toll"] = "Lens inches",
        ["LTT lubatud"] = "LTT enabled",
        ["LTT mudel"] = "LTT model",
        ["Klassireegel"] = "Class rule",
        ["LTT tabeli allikas"] = "LTT table source",
        ["lst"] = "LST",
        ["Nurgamudel"] = "Corner model",
        ["NC-tsükkel nurga kohta s"] = "NC cycle per corner s",
        ["Gaasi tunnihind €/h"] = "Gas hourly cost €/h",
        ["Kulumaterjalide tunnihind €/h"] = "Consumables hourly cost €/h",
        ["Pealesõit"] = "Lead-in",
        ["PierceLine PCS"] = "PierceLine PCS setting",
        ["KK tegur × t, calculate varureegel"] = "KK factor × thickness, calculate fallback",
        ["MK tegur × t, calculate varureegel"] = "MK factor × thickness, calculate fallback",
        ["Variandi reeglid"] = "Variant rules",
        ["Boost-mudeli parameetrid"] = "Boost model parameters",
        ["Alguse kiirendus m/s²"] = "Initial acceleration m/s²",
        ["Nurga lisaaeg s"] = "Additional corner time s",
        ["Ettenihke kordaja"] = "Feed multiplier",
        ["Torke kordaja"] = "Piercing multiplier",
        ["Pealesõidu kordaja"] = "Lead-in multiplier",
        ["Detaili sisene kiirkäik m/min"] = "Rapid travel within part m/min",
        ["KK piir × t"] = "KK limit × thickness",
        ["MK piir × t"] = "MK limit × thickness",
        ["Nurgajahutuse kordaja"] = "Corner cooling multiplier",
        ["Automaatne piir on vähemalt 4 GB, kui arvutis on 8 GB mälu või rohkem (väiksemas arvutis veerand mälust): nii ei peatu tavalised tööd siis, kui teised programmid on vaba mälu enda alla võtnud. Piir ei ole kunagi alla 512 MB ega üle arvuti mälu."] = "The automatic limit is at least 4 GB on a computer with 8 GB of memory or more (one quarter of memory on smaller computers), so ordinary jobs do not stop when other programs use the available memory. The limit is never below 512 MB or above the computer's total memory."
    };
}
