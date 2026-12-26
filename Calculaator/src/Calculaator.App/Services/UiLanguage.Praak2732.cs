namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Kiri v2 (Jüri 08.11): praagi protsent ja jäägi miinimum laius inglise keeles – Nestingu „Tulemus” (PRAAK / SCRAP, „Paigutus”
/// endise „Statistika” asemel, „Aktiivne leht” ridadena), kokkuvõtte paan „Praak” ja Seaded → „Jäägi miinimum laius (mm)”.
/// UiLanguage leiab välja English27* peegeldusega; koodis olevad tekstid tulevad L(et, en)-ist.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2732Praak = new(StringComparer.Ordinal)
    {
        // Kokkuvõtte paan ja suur kaart
        ["Praak"] = "Scrap",
        ["Praak / scrap"] = "Scrap",
        ["Praak % = (kulu − detailide netopind) / kulu × 100, kõik lehed kokku (korduvad lehed kaasa)."] =
            "Scrap % = (consumed − net part area) / consumed × 100, all sheets together (repeated sheets included).",
        ["Praak % = (kulu − detailide netopind) / kulu × 100, kõik lehed kokku. Detailide augud on praak. Praak % on ka Kalkulatsiooni Excelis (leht „Nesting”); Monitori faili veerg B on sama praak, üks arv masina ja materjali kohta."] =
            "Scrap % = (consumed − net part area) / consumed × 100, all sheets together. Part holes are scrap. Scrap % is also in the Calculation Excel (sheet “Nesting”); column B of the Monitor file is the same scrap, one figure per machine and material.",
        // „Paigutus” (endine „Statistika”)
        ["Paigutus"] = "Layout",
        ["Detailide pind"] = "Part area",
        ["Detailide netopind (välisõõtmise pind miinus augud), korduvad lehed kaasa."] = "Net part area (outer contour minus holes), repeated sheets included.",
        ["Kulu"] = "Consumed",
        ["Praak m²"] = "Scrap m²",
        ["Praak %"] = "Scrap %",
        // „Aktiivne leht” ridadena
        ["Paigutus"] = "Layout",
        ["Lehe mõõt"] = "Sheet size",
        ["Detaile lehel"] = "Parts on sheet",
        ["Kasutatud pikkus"] = "Used length",
        // Seaded → Nesting ja eksport
        ["Jäägi miinimum laius (mm)"] = "Minimum remnant width (mm)",
        ["nest_min_remnant_mm: jääk, mis on sellest kitsam, ei ole kasutatav – see arvestatakse materjali kulu ja praagi alla (Tulemus, lõuendi jääk, Kalkulatsiooni Exceli praak %). 0 = iga jääk on kasutatav, vaikimisi 300 mm, vahemik 0–5000."] =
            "nest_min_remnant_mm: a remnant narrower than this is not usable – it is counted as consumed material and scrap (Result, the remnant on the canvas, the Calculation Excel scrap %). 0 = every remnant is usable, default 300 mm, range 0–5000.",
        ["Jäägi miinimum laius peab olema arv 0…5000 mm (nt 300)."] = "The minimum remnant width must be a number 0…5000 mm (e.g. 300).",
    };
}
