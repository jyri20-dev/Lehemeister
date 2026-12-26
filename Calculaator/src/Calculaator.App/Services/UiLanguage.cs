using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// First stage of the bilingual UI. Original Estonian values are retained on each element,
/// so changing the language back restores the original wording without reopening the program.
/// Unlisted strings retain their original value until their translations are reviewed.
/// </summary>
public static partial class UiLanguage
{
    private sealed class Source { public Dictionary<string, string> Values { get; } = new(); }
    private static readonly ConditionalWeakTable<DependencyObject, Source> Original = new();

    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["Kalkulatsioon"] = "Calculation", ["Nesting"] = "Nesting", ["Pakkumised"] = "Quotes",
        ["Materjalid"] = "Materials", ["Masinad"] = "Machines", ["Kliendid"] = "Customers",
        ["Hinnastamine"] = "Pricing", ["Tehnoloogiad"] = "Technologies",
        ["Seaded"] = "Settings", ["Sätted"] = "Settings", ["Üldseaded"] = "General settings",
        ["Materjalid ja tootmine"] = "Materials and production",
        ["Kliendid ja hinnad"] = "Customers and pricing",
        ["Paigutus ja arvutus"] = "Layout and calculation",
        ["Programm ja haldus"] = "Application and administration",
        ["Olen kõik hoiatused läbi vaadanud"] = "I have reviewed all warnings",
        ["3. ENNE JÄTKAMIST KONTROLLI"] = "3. CHECK BEFORE CONTINUING",
        ["Näita käivitamisel arvutiprogrammi ja brauseri valikut"] = "Offer desktop or browser when starting",
        ["Vaikimisi avaneb arvutiprogramm. Valikuaken ilmub ainult siis, kui see linnuke on märgitud ja serveriühendus seadistatud. Eelistus salvestub nupuga „Salvesta ühendus”."] =
            "The desktop app opens by default. The choice appears only when this box is checked and a server connection is configured. Save this preference with Save connection.",
        ["Pealeht"] = "Dashboard", ["Logid"] = "Logs", ["Salvesta klient"] = "Save customer",
        ["Joonise puhastaja"] = "Drawing cleaner", ["DXF korrastaja"] = "DXF sorter",
        ["Programmi info ja muudatused..."] = "About and release notes...",
        ["tollid"] = "inches", ["ühikuta"] = "no units",
        ["Eemalda lisatöö"] = "Remove operation", ["+ Lisa lehemõõt"] = "+ Add sheet size",
        ["KLIENT"] = "CUSTOMER", ["PARTIID"] = "BATCHES", ["Calculaator"] = "Calculator", ["Tabel"] = "Table", ["Ekspordi  ▾"] = "Export  ▾",
        ["Lohista failid siia"] = "Drop files here", ["Komplektid"] = "Sets", ["Detailid"] = "Parts",
        ["Reeglid"] = "Rules", ["Detaili info"] = "Part info", ["Kasutus"] = "Usage", ["LEHED"] = "SHEETS",
        ["Ladumise suund"] = "Laying direction", ["Pikem külg piki lehte"] = "Long side along the sheet", ["Jäägi arvestus"] = "Remainder",
        ["Aktiivne leht"] = "Active sheet", ["Töökavad"] = "Work plans", ["Muuda partii pinki / materjali"] = "Change batch machine / material",
        ["Monitori XLSX (nesting)"] = "Monitor XLSX (nesting)", ["Kalkulatsiooni Excel (Monitor + hinnajaotus)"] = "Calculation Excel (Monitor + breakdown)",
        ["DXF paigutus"] = "DXF layout", ["XML paigutus"] = "XML layout", ["+ Uus partii"] = "+ New batch",
        ["Nesti kõik partiid"] = "Nest all batches", ["TOOTMINE"] = "PRODUCTION", ["SEADISTUSED"] = "SETTINGS",
        ["MUUD"] = "OTHER", ["Andmebaas"] = "Database", ["Ühendatud"] = "Connected",
        ["Valmis"] = "Ready", ["_Fail"] = "_File", ["_Uus projekt"] = "_New project",
        ["_Ava projekt..."] = "_Open project...", ["_Salvesta projekt (koos nestinguga)"] = "_Save project (including nesting)", ["Salvesta uue nimega…"] = "Save as…", ["Taasta salvestamata töö…"] = "Restore unsaved work…",
        ["_Välju"] = "E_xit", ["_Impordi"] = "_Import", ["_Seaded"] = "_Settings", ["_Abi"] = "_Help",
        ["CAD kalkulatsiooni..."] = "CAD to calculation...", ["CAD nestingusse..."] = "CAD to nesting...",
        ["Üldine ja hinnastamine"] = "General and pricing", ["Nesting ja eksport"] = "Nesting and export",
        ["Server ja failid"] = "Server and files", ["Keel"] = "Language", ["Üldised"] = "General",
        ["Hinnakujundus"] = "Pricing", ["Hinna valem"] = "Price formula", ["Nesting"] = "Nesting",
        ["UI fondi suurus"] = "UI font size", ["Kasumimarginaal (%)"] = "Profit margin (%)",
        ["Üldkulud (%)"] = "Overheads (%)", ["Min osa hind (€)"] = "Minimum part price (€)",
        ["Min vahe (mm)"] = "Minimum spacing (mm)", ["Ääremarginaal õhuke (mm)"] = "Edge margin, thin (mm)",
        ["Ääremarginaal paks (mm)"] = "Edge margin, thick (mm)", ["Pööramissamm (°)"] = "Rotation step (°)",
        ["Nesting profiil"] = "Nesting profile", ["Lubada pööramine"] = "Allow rotation",
        ["Augu nesting"] = "Nest in holes", ["Masinate kiirused"] = "Machine speeds",
        ["Kiirliikumine (mm/min)"] = "Rapid travel (mm/min)", ["Monitor eksport"] = "Monitor export",
        ["LÕIKEAJA ALLIKAS"] = "CUTTING TIME SOURCE",
        ["Millest detaili lõikeaeg arvutatakse. Valik salvestub koos teiste seadetega ja kalkulatsiooni read arvutatakse kohe ümber."] =
            "Where the part cutting time comes from. The choice is saved with the other settings and the calculation rows are recalculated at once.",
        ["Automaatne (TruTops LTT → lõikefailidest genereeritud kalibreering → tehnoloogiareeglid)"] =
            "Automatic (TruTops LTT → calibration generated from cutting files → technology rules)",
        ["Calculaatori andmebaas (TruTops LTT tabel)"] = "Calculator database (TruTops LTT table)",
        ["Genereeritud LTT lõikefailidest (BySofti kalibreering)"] = "Generated from LTT cutting files (BySoft calibration)",
        ["Senine järjekord: LTT grupiga seotud masinal TruTops LTT tabel; rea puudumisel BySofti lõikefailidest genereeritud kalibreering; selle puudumisel tehnoloogiareeglid."] =
            "The previous order: on a machine mapped to an LTT group the TruTops LTT table; if the row is missing, the calibration generated from BySoft cutting files; failing that, the technology rules.",
        ["Ainult TruTops LTT tabel (Lõikeparameetrite leht). Kui masin pole LTT grupiga seotud või rida puudub, tuleb aeg tehnoloogiareeglitest ja on märgitud kalibreerimata; BySofti kalibreeringut ei kasutata."] =
            "Only the TruTops LTT table (Cutting parameters page). If the machine is not mapped to an LTT group or the row is missing, the time comes from the technology rules and is marked uncalibrated; the BySoft calibration is not used.",
        ["TruTops LTT tabel jäetakse vahele: aeg tuleb BySofti lõikefailidest genereeritud kalibreeringust (cut_time_calibration.json), selle puudumisel tehnoloogiareeglitest."] =
            "The TruTops LTT table is skipped: the time comes from the calibration generated from BySoft cutting files (cut_time_calibration.json), failing that from the technology rules.",
        ["Server ja andmeallikas"] = "Server and data source", ["Kohalik arvuti"] = "Local computer",
        ["Ühine server"] = "Shared server", ["Serveri HTTPS-aadress"] = "Server HTTPS address",
        ["Ühendusvõti"] = "Access key", ["Kontrolli ühendust"] = "Test connection",
        ["Rakenda valik"] = "Apply selection", ["Konfiguratsioonifailid"] = "Configuration files",
        ["Salvesta"] = "Save", ["Tühista"] = "Cancel", ["Katkesta"] = "Cancel",
        ["Eemalda"] = "Remove", ["Eemalda valitud"] = "Remove selected", ["Tühjenda"] = "Clear",
        ["Värskenda"] = "Refresh", ["Otsi:"] = "Search:", ["Kogus:"] = "Quantity:",
        ["Klient:"] = "Customer:", ["Materjal:"] = "Material:", ["Masin:"] = "Machine:",
        ["Vali masin"] = "Select machine", ["Gaas:"] = "Gas:", ["Automaatne"] = "Automatic",
        ["Komplektid:"] = "Sets:", ["komplekti"] = "sets", ["Kogus"] = "Quantity",
        ["Ühikuhind"] = "Unit price", ["Kogusumma"] = "Total", ["Materjal"] = "Material",
        ["LÕIKEAEG"] = "CUTTING TIME", ["Kasutegur"] = "Utilization",
        ["Detaili nimi"] = "Part name", ["Laius mm"] = "Width mm", ["Kõrgus mm"] = "Height mm",
        ["Paksus"] = "Thickness", ["Materjal"] = "Material", ["Läbistusi"] = "Pierces",
        ["Kaal kg"] = "Weight kg", ["Aeg min"] = "Time min", ["Summa €"] = "Total €",
        ["Impordi CAD"] = "Import CAD", ["Ekspordi DXF paigutus"] = "Export DXF layout",
        ["PDF lehtedega"] = "PDF with layouts", ["Peida lõikeaeg kliendi PDF-is"] = "Hide cutting time in customer PDF",
        ["ARVUTA JA EKSPORT"] = "CALCULATE AND EXPORT", ["LEHED JA VAADE"] = "SHEETS AND VIEW",
        ["VALITUD DETAIL"] = "SELECTED PART", ["Käsitsi"] = "Manual", ["Sobita"] = "Fit",
        ["Lisa valitud lehele"] = "Add to selected sheet", ["LEHESUURUSED"] = "SHEET SIZES",
        ["Leht 1 (peamine)"] = "Sheet 1 (primary)", ["Leht 2"] = "Sheet 2", ["Leht 3"] = "Sheet 3",
        ["Reeglid"] = "Rules", ["Vahe mm"] = "Spacing mm", ["Aar mm"] = "Margin mm",
        ["Prioriteet"] = "Priority", ["Aeg"] = "Time", ["Nurgad"] = "Angles",
        ["Peegeldus"] = "Mirror", ["Luba kõigil detailidel"] = "Allow for all parts",
        ["LEHTEDE EELVAAATED"] = "SHEET PREVIEWS", ["Eelmine leht"] = "Previous sheet",
        ["Järgmine leht"] = "Next sheet", ["KASUTUS / UTILISATSIOON"] = "UTILIZATION",
        ["STATISTIKA"] = "STATISTICS", ["Lehti kokku"] = "Sheets total",
        ["Detaile paigutatud"] = "Parts placed", ["Materjal m²"] = "Material m²",
        ["Kulunud pind"] = "Used area", ["Kasutamata pind"] = "Unused area",
        ["Pööramissamm"] = "Rotation step", ["INFO"] = "INFO",
        ["Lehe laius"] = "Sheet width", ["Lehe kõrgus"] = "Sheet height",
        ["Detaili vahe"] = "Part spacing", ["Serva varu"] = "Edge margin",
        ["Nimi"] = "Name", ["Laius"] = "Width", ["Kõrgus"] = "Height",
        ["Mõõt (mm)"] = "Size (mm)", ["DETAILI NIMI"] = "PART NAME", ["MÕÕT (mm)"] = "SIZE (mm)",
        ["Kinnita detailide mõõdud"] = "Confirm part dimensions",
        ["Kõik mõõdud loetakse millimeetrites. Kontrolli nimi ja mõõt enne importi."] =
            "All sizes are interpreted in millimetres. Check each name and size before importing.",
        ["✓  Kinnita"] = "✓  Confirm", ["📥  Impordi CSV"] = "📥  Import CSV",
        ["📤  Ekspordi CSV"] = "📤  Export CSV", ["Impordi JSON"] = "Import JSON",
        ["Ekspordi JSON"] = "Export JSON", ["💾  Salvesta hinnad"] = "💾  Save prices",
        ["＋  Lisa klient"] = "＋  Add customer", ["Salvesta nimi"] = "Save name",
        ["Otsi kliendi nime järgi"] = "Search customers by name",
        ["Otsi nime, marki või rühma järgi"] = "Search by name, grade or group",
        ["⚡  Masinate võrdlus"] = "⚡  Compare machines", ["Masinate võrdlus"] = "Machine comparison",
        ["Märkused:"] = "Notes:", ["Staatus:"] = "Status:", ["Uuenda"] = "Update",
        ["Kustuta"] = "Delete", ["Kõik"] = "All", ["Mustand"] = "Draft",
        ["Saadetud"] = "Sent", ["Aktsepteeritud"] = "Accepted", ["Tagasi lükatud"] = "Rejected",
        ["Kuupäev"] = "Date", ["Koguhind"] = "Total price",
        ["Firma andmed PDF-aruandel"] = "Company details on PDF report",
        ["Siia sisestatud andmed ja logo ilmuvad kliendile prinditava nestingu PDF-i päises."] =
            "These details and the logo appear in the header of the customer-facing nesting PDF.",
        ["Firma nimi"] = "Company name", ["Registrikood"] = "Registration number",
        ["KMKR number"] = "VAT number", ["Aadress"] = "Address",
        ["E-post"] = "Email", ["Telefon"] = "Phone", ["Firma logo"] = "Company logo",
        ["Vali logo..."] = "Choose logo...",
        ["Mida kliendile saadetavas PDF-is peita?"] = "What should be hidden in the customer PDF?",
        ["Linnukesega märgitud andmeid aruandesse ei lisata. Enne salvestamist saad valikuid muuta."] =
            "Checked fields are omitted from the report. Review the selections before saving.",
        ["Masina nimi"] = "Machine name", ["Detailide ja lehtede lõikeaeg"] = "Part and sheet cutting times",
        ["Jääk ja kasuliku jäägi mõõdud"] = "Remnant and reusable remnant dimensions",
        ["Materjalipind ja kulunud pind"] = "Sheet area and used material area",
        ["Lehtede kasutusprotsent"] = "Sheet utilization percentage",
        ["Detailide vahe ja ääre mõõt"] = "Part spacing and edge margin",
        ["Kliendi nimi, materjal, paksus, lehtede mõõdud, detailide joonised ja kogused jäävad aruandesse."] =
            "Customer, material, thickness, sheet sizes, layout drawings and quantities remain in the report.",
        ["Näita kõiki andmeid"] = "Show all fields", ["Edasi: salvesta PDF"] = "Next: save PDF",
        ["PDF-aruande andmed"] = "PDF report fields",
        ["CNC Laser Nesting · Kalkulatsioon"] = "CNC laser nesting · Calculation",
        ["Lõikeparameetrid"] = "Cutting parameters", ["Lõikeparameetrid (TruTops LTT)"] = "Cutting parameters (TruTops LTT)",
        ["Detail: —"] = "Part: —", ["Sama detail · kõik aktiivset masinad"] = "Same part · all active machines",
        ["Lõikeaeg min"] = "Cutting time min", ["Lõikeaeg"] = "Cutting time",
        ["Materjal €"] = "Material €", ["Lõikamine €"] = "Cutting €",
        ["Ühikuhind €"] = "Unit price €", ["Ühikuhind"] = "Unit price",
        ["↗  Ava kalkulatsioonis"] = "↗  Open in calculation",
        ["🧮  Kalkulatsiooni audit logi"] = "🧮  Calculation audit log",
        ["ℹ  TruTops Calculate stiilis kalkulatsiooni logi"] = "ℹ  TruTops Calculate style calculation log",
        [" Materjal = pind × €/m² + kaal × €/kg"] = " Material = area × €/m² + weight × €/kg",
        [" Masin = lõikeaeg × €/h + torkimised"] = " Machine = cutting time × €/h + pierces",
        [" Koguhind = (mat + masin) × (1+üldk%) × (1+marginaal%)"] =
            " Total = (material + machine) × (1+overhead%) × (1+margin%)",
        ["LTT väike kontuur (KK) kuni × paksus"] = "LTT small contour (KK) up to × thickness",
        ["LTT keskmine kontuur (MK) kuni × paksus"] = "LTT medium contour (MK) up to × thickness",
        ["Ettevõtte/kliendi nimi (veerg H)"] = "Company/customer name (column H)",
        ["Laseravad ja tunnimäärad"] = "Laser machines and hourly rates",
        ["Rakenduse sätted"] = "Application settings", ["Lõikekiiruse reeglid"] = "Cutting speed rules",
        ["Lõikekiiruse baas"] = "Cutting speed base", ["Baas: 24 kW Disk laser, N₂ gaas."] = "Base: 24 kW disk laser, N₂ gas.",
        ["Skaleeritakse võimsuse ruutjuure järgi."] = "Scaled by the square root of power.",
        ["Pööra valitud detaili (Nesting)"] = "Rotate the selected part (Nesting)",
        ["🗑  Kustuta valitud"] = "🗑  Delete selected", ["↺  Värskenda"] = "↺  Refresh",
        ["Rühm"] = "Group", ["Rühm:"] = "Group:", ["Üldine hinnakujundus"] = "General pricing",
        ["Üldkulud %"] = "Overheads %", ["Miinimumhind detaili kohta €"] = "Minimum price per part €",
        ["Jäägi kulutegur (osa materjali hinnast)"] = "Remnant cost factor (part of material price)",
        ["⬆  Impordi .rpt…"] = "⬆  Import .rpt…", ["⬆  Impordi xlsx…"] = "⬆  Import xlsx…",
        ["⬆  Impordi csv…"] = "⬆  Import csv…", ["⬇  Ekspordi xlsx…"] = "⬇  Export xlsx…",
        ["⬇  Ekspordi csv…"] = "⬇  Export csv…", ["⬇  Ekspordi .rpt…"] = "⬇  Export .rpt…",
        ["Värskenda serverist"] = "Refresh from server", ["Võimsus W"] = "Power W",
        ["Täpne paksus (nt 2 või 0,5); tühi = kõik."] = "Exact thickness (e.g. 2 or 0.5); blank = all.",
        ["Düüs"] = "Nozzle", ["Rea kõik veerud"] = "All row columns", ["Väärtus"] = "Value",
        ["Lisatööd"] = "Additional operations", ["Lisatööd"] = "Additional operations",
        ["Lisatud tööd"] = "Added operations", ["Ühik"] = "Unit", ["Tk hind €"] = "Unit price €",
        ["Kokku €"] = "Total €", ["Lisatööd kokku:"] = "Additional operations total:",
        ["Vana projekti lisatöö kogus; korrutab hinda ja aega"] = "Operation quantity from an old project; multiplies price and time",
        ["  Arvuta nesting"] = "  Calculate nesting", ["Pööra 90°"] = "Rotate 90°",
        ["Sisesta pööramissamm kraadides"] = "Enter rotation step in degrees",
        ["DETAILID KÄSITSI PAIGUTUSEKS / ÜLEMISEST RIBAST"] = "PARTS FOR MANUAL PLACEMENT / TOP BAR",
        ["Väikseim esimesena"] = "Smallest first", ["Kasutamata pind hõlmab ka detailide vahele jäävat pinda; tervikliku lõigatava jäägi mõõt on lehtede kaartidel."] =
            "Unused area includes gaps between parts; reusable offcut dimensions appear on sheet cards.",
        ["Vali detail ülemisest ribast ja lisa see aktiivsele lehele."] = "Select a part from the top bar and add it to the active sheet.",
        ["Proovin erinevaid paigutusi ja kontrollin kokkupõrkeid."] = "Trying layouts and checking collisions.",
        ["Lõpetab arvutuse ja jätab alles seni parima kontrollitud paigutuse."] =
            "Stops calculation and keeps the best verified layout so far.",
        ["📂  Ava materials.json"] = "📂  Open materials.json", ["✕  Tühjenda filter"] = "✕  Clear filter",
        ["📥  Ekspordi CSV"] = "📥  Export CSV", ["📁  CAD fail"] = "📁  CAD file",
        ["✕  Eemalda"] = "✕  Remove", ["→  Nesting"] = "→  Nesting",
        ["⚙  Lisatööd"] = "⚙  Additional operations", ["⚙  Lisatöö kõigile"] = "⚙  Operation for all",
        ["Jääk"] = "Remnant", ["Lõikamine"] = "Cutting", ["Üldkulud"] = "Overheads",
        ["Lõikeparameetrid"] = "Cutting parameters", ["Lõikekiirus"] = "Cutting speed",
        ["Masina + materjal + paksus → lõikekiirus, kerf, pierce time, lead-in"] =
            "Machine + material + thickness → speed, kerf, pierce time and lead-in",
        ["＋  Lisa reegel"] = "＋  Add rule", ["✕  Kustuta"] = "✕  Delete",
        ["💾  Salvesta kõik"] = "💾  Save all", ["↓  Ekspordi JSON"] = "↓  Export JSON",
        ["↑  Impordi JSON"] = "↑  Import JSON", ["Materjali rühm"] = "Material group",
        ["Märkused"] = "Notes", ["Lõikekiirus (mm/min)"] = "Cutting speed (mm/min)",
        ["Ümmargune · Kanttoru · Ristkülik"] = "Round · Square · Rectangle",
        ["Toru tüüp"] = "Tube type", ["Ümmargune toru"] = "Round tube",
        ["Ristkülikukujuline"] = "Rectangular", ["Välisläbimõõt (mm)"] = "Outer diameter (mm)",
        ["Kõrgus (mm)"] = "Height (mm)", ["Materjali tihedus (kg/dm³)"] = "Material density (kg/dm³)",
        ["Ristlõikepindala (cm²)"] = "Cross-sectional area (cm²)",
        ["Lõikude nimekiri (Cut List)"] = "Cut list", ["＋  Lisa lõige"] = "＋  Add cut",
        ["⚡  Optimeeri"] = "⚡  Optimize", ["Nurk °"] = "Angle °",
        ["JÄÄK (mm)"] = "REMNANT (mm)", ["Lõigete arv"] = "Number of cuts",
        ["SVGnest – kohalik offline nesting"] = "SVGnest – local offline nesting",
        ["Käivita SVGnest"] = "Start SVGnest", ["＋ Lisa masin"] = "＋ Add machine",
        // Masinad: lisa/eemalda/import/eksport (v2), TruTopsi masin (Masinagruppid.xlsx), uue masina dialoog
        ["➕  Lisa masin"] = "➕  Add machine", ["🗑  Eemalda masin"] = "🗑  Remove machine",
        ["📥  Impordi…"] = "📥  Import…", ["📤  Ekspordi…"] = "📤  Export…",
        ["TruTops"] = "TruTops", ["TRUTOPSI MASIN (Masinagruppid.xlsx)"] = "TRUTOPS MACHINE (Masinagruppid.xlsx)",
        ["TruTopsi masin (Nimetus1)"] = "TruTops machine (Nimetus1)", ["Laseriallikas (Nimetus2)"] = "Laser source (Nimetus2)",
        ["TruTopsi masina id"] = "TruTops machine id", ["Märkus"] = "Note",
        ["Lisa masin"] = "Add machine", ["Masina nimi"] = "Machine name",
        ["Kopeeri seaded masinalt (mall)"] = "Copy settings from machine (template)", ["✓  Lisa masin"] = "✓  Add machine",
        ["Eemalda masin"] = "Remove machine", ["Kinnita eemaldamine"] = "Confirm removal",
        ["Masinagruppide import"] = "Machine group import", ["Masinate import: vigane fail"] = "Machine import: invalid file",
        // Seaded: settings.json import/eksport (v2)
        ["📥  Impordi settings.json"] = "📥  Import settings.json", ["📤  Ekspordi settings.json"] = "📤  Export settings.json",
        ["Seadete import"] = "Settings import", ["Seadete eksport"] = "Settings export",
        ["Seadete import: vigane fail"] = "Settings import: invalid file",
        ["💾  Salvesta muutused"] = "💾  Save changes", ["Võimsus kW"] = "Power kW",
        ["Tunnimäär €/h"] = "Hourly rate €/h", ["TRUTOPS LTT (lõikeparameetrid)"] = "TRUTOPS LTT (cutting parameters)",
        ["LTT võimsus W"] = "LTT power W", ["AIR (suruõhk)"] = "AIR (compressed air)",
        ["Nurga kiirendus m/s²"] = "Corner acceleration m/s²",
        // TruTops Calculate: aktiivsusfaktor, LTT aja korrektsioon, operaatori kulu (Masinad, Seaded, hinnajaotus)
        ["TRUTOPS CALCULATE (aktiivsus ja aja korrektsioon)"] = "TRUTOPS CALCULATE (activity and time correction)",
        ["Aktiivsusfaktor %"] = "Activity factor %", ["LTT aja korrektsioon %"] = "LTT time correction %",
        ["TruTops Calculate'i Tätigkeitsfaktor: kui suure osa masinaajast on operaator seotud. Mõjutab operaatori kulu, ei muuda lõikeaega (kontrollitud 20 TB Works detailiga: STAR12 50 % → aeg = LTT aeg × 1,0)."] =
            "TruTops Calculate's Tätigkeitsfaktor: the share of machine time the operator is tied up. Affects the operator cost, does not change the cutting time (checked with 20 TB Works parts: STAR12 50 % → time = LTT time × 1.0).",
        ["Korrutab LTT lõikeaega. 100 = TruTopsi aeg; muu väärtus muudab Monitori xlsx ajad TruTopsist erinevaks."] =
            "Multiplies the LTT cutting time. 100 = the TruTops time; any other value makes the Monitor xlsx times differ from TruTops.",
        ["Operaatori tunnihind €/h"] = "Operator hourly rate €/h",
        ["Aktiivsusfaktor skaleerib lõikeaega (ainult kui TruTops seda tõesti teeb)"] = "Activity factor scales the cutting time (only if TruTops really does so)",
        ["Operaator"] = "Operator",
        // Inimfaktor: käsitsemisajad (Masinad, Seaded, Nestingu statistika, hinnajaotus)
        ["INIMFAKTOR (käsitsemisajad)"] = "HUMAN FACTOR (handling times)", ["INIMFAKTOR"] = "HUMAN FACTOR", ["Inimfaktor"] = "Human factor",
        ["Lehe pealepanek min"] = "Sheet loading min", ["Lehe mahavõtt + restvõre min"] = "Sheet unloading + skeleton min",
        ["Laua puhastus min"] = "Table cleaning min", ["Paleti/laua vahetus min"] = "Pallet/table change min",
        ["Detaili käsitsemine s/tk"] = "Part handling s/pc",
        ["Töö inimfaktor = lehti × (pealepanek + mahavõtt + puhastus + palett) + detaile × s/tk. Lõikeaega ei muuda."] =
            "Job human factor = sheets × (loading + unloading + cleaning + pallet) + parts × s/pc. Does not change the cutting time.",
        ["Operaatori käsitsemisajad, mis ei ole lõikeaeg: lehe kohta (pealepanek, mahavõtt + restvõre, laua puhastus, paleti vahetus) ja detaili kohta (sorteerimine). TruTops Calculate'is on samad ajad töökoha küljes (Beladen / Entladen / Restgitter / Palettenwechsel), FinEstil 0. Näidatakse Nestingu statistikas ja PDF-is eraldi reana; Monitori xlsx aegadesse läheb ainult Seadete lülitiga."] =
            "Operator handling times that are not cutting time: per sheet (loading, unloading + skeleton, table cleaning, pallet change) and per part (sorting). TruTops Calculate keeps the same times on the work centre (Beladen / Entladen / Restgitter / Palettenwechsel), FinEst has 0. Shown in the nesting statistics and as a separate PDF line; added to the Monitor xlsx times only with the Settings switch.",
        ["Inimfaktor lisatakse Monitori xlsx aegadesse"] = "Add the human factor to the Monitor xlsx times",
        ["Inimfaktor näidatakse PDF-is eraldi reana"] = "Show the human factor as a separate PDF line",
        ["Operaatori käsitsemisajad (lehe pealepanek, mahavõtt, laua puhastus, paleti vahetus, detaili sorteerimine) seatakse Masinate lehel. Nestingu statistikas ja hinnajaotuses on need alati eraldi ajana."] =
            "Operator handling times (sheet loading, unloading, table cleaning, pallet change, part sorting) are set on the Machines page. In the nesting statistics and the price breakdown they are always a separate time.",
        ["Toorlehe masinale panek, minutit iga füüsilise lehe kohta (TruTops Beladen). 0 = ei arvestata."] =
            "Loading the raw sheet onto the machine, minutes per physical sheet (TruTops Beladen). 0 = not counted.",
        ["Lõigatud lehe mahavõtt ja restvõre eemaldus, minutit lehe kohta (TruTops Entladen + Restgitter-Entnahme)."] =
            "Unloading the cut sheet and removing the skeleton, minutes per sheet (TruTops Entladen + Restgitter-Entnahme).",
        ["Lõikelaua (restide) puhastus, minutit lehe kohta."] = "Cleaning the cutting table (slats), minutes per sheet.",
        ["Paleti või vahetuslaua vahetus, minutit lehe kohta (TruTops Palettenwechsel)."] =
            "Pallet or shuttle table change, minutes per sheet (TruTops Palettenwechsel).",
        ["Detaili lehelt võtmine ja sorteerimine, SEKUNDIT iga tüki kohta. Kalkulatsiooni hinnajaotuses rida „Inimfaktor” (min tüki kohta)."] =
            "Removing the part from the sheet and sorting it, SECONDS per piece. Shown as the \"Human factor\" line (min per piece) in the calculation price breakdown.",
        ["Vaikimisi väljas: Table p. 1 ajad (veerud C/D) = TruTopsi ajad. Sisselülitatuna lisatakse iga detaili tüki ajale tema osa lehe käsitsemisajast (lehe minutid / lehel olevad tükid) + detaili käsitsemine; C = D × kogus. Eksport hoiatab, et ajad ei võrdu TruTopsiga."] =
            "Off by default: Table p. 1 times (columns C/D) = TruTops times. When on, each part's time per piece gets its share of the sheet handling time (sheet minutes / pieces on the sheet) + part handling; C = D × quantity. The export warns that the times do not equal TruTops.",
        ["Nestingu PDF-i kokkuvõttes rida „Inimfaktor (käsitsemine): N min” ja töö koguaeg „Lõikeaeg + inimfaktor”. Kliendi-PDF (lõikeaeg peidetud) peidab selle koos lõikeajaga."] =
            "Nesting PDF summary line \"Human factor (handling): N min\" and the job total \"Cutting time + human factor\". A customer PDF (cutting time hidden) hides it together with the cutting time.",
        ["Lisa detail käsitsi"] = "Add part manually", ["Märkus (vabatahtlik)"] = "Note (optional)",
        ["Käsitsi lisatud"] = "Added manually", ["✓  Lisa detail"] = "✓  Add part",
        ["Dxf mõõtude kinnitus"] = "Confirm DXF sizes", ["DXF mõõtude kinnitus"] = "Confirm DXF sizes",
        ["↺  Uuenda"] = "↺  Refresh", ["💾  Ekspordi"] = "💾  Export",
        ["📂  Logikaust"] = "📂  Log folder", ["✕  Tühjenda"] = "✕  Clear",
        ["Rakenduse logi · app.log"] = "Application log · app.log",
        ["Lisatöö"] = "Additional operation", ["💶  Näita hinda kalkulatsioonis"] = "💶  Show prices in calculation",
        ["🗂️  Näita „Impordi CAD” nestingul"] = "🗂️  Show Import CAD on nesting page",
        ["Tühi = arvutatakse automaatselt ristkülikust"] = "Blank = calculated automatically from rectangle",
        ["✓  Töötab"] = "✓  Working", ["Töövoog"] = "Workflow", ["✓  Tehtud"] = "✓  Done",
        ["4 strateegiat · True-shape"] = "4 strategies · True-shape",
        ["Kontuuride aheldamine · Pindala"] = "Contour joining · Area",
        ["Suletud/avatud kontuurid · Pierce count"] = "Closed/open contours · Pierce count",
        ["Materjal + masina lõikeaeg"] = "Material + machine cutting time",
        ["Gaas · Kulumaterjalid · Marginaal"] = "Gas · Consumables · Margin",
        ["0°/90° rotatsioon"] = "0°/90° rotation",
        ["Mitme lehe tugi · Materjali kasutus"] = "Multiple sheets · Material utilization",
        ["Fail › Salvesta / Ava (.fsp)"] = "File › Save / Open (.fsp)",
        ["→  Järgmised sammud"] = "→  Next steps",
        ["• MaxRects nesting + mitme lehe tugi"] = "• MaxRects nesting + multiple sheets",
        ["• Excel eksport (ClosedXML)"] = "• Excel export (ClosedXML)",
        ["• SQLite pakkumiste ajalugu"] = "• SQLite quote history",
        ["• Config JSON valideerimine käivitamisel"] = "• Validate config JSON on startup",
        ["• Toolpath planeerimine (lead-in/out geomeetria)"] = "• Toolpath planning (lead-in/out geometry)",
        ["• Mitme detaili tuvastus ühes DXF-is"] = "• Detect multiple parts in one DXF",
        ["• Toru moodul (round tube unwrap + cut list)"] = "• Tube module (unwrap + cut list)",
        ["• DI konteiner (asenda SharedState static)"] = "• DI container (replace static SharedState)",
        ["• Suletud/avatud kontuuride marker + pierce count"] = "• Closed/open contour markers + pierce count",
        ["Lisatakse üldkuludega korrigeeritud netohinnale."] = "Added to net price after overheads.",
        ["Lisatakse materjali+lõikamise netokulule enne marginaali."] =
            "Added to the net material and cutting cost before margin.",
        ["Ühikuhind ei lange kunagi sellest väiksemaks."] = "The unit price cannot fall below this value.",
        ["Nt 0,01 = 1% materjali kulust lisatakse lõikejäägi katteks."] =
            "For example, 0.01 adds 1% of material cost to cover cutting remnants.",
        ["Selle programmi xlsx-eksport (leht LTT), nt pärast Excelis parandamist."] =
            "This application's xlsx export (LTT sheet), e.g. after editing it in Excel.",
        ["Laeb ühise serveri viimase lõikeparameetrite tabeli."] =
            "Loads the latest cutting parameters from the shared server.",
        ["Lisa detailile lisatööd: painutamine, keermestamine, jne."] =
            "Add operations to the part: bending, threading, etc.",
        ["Komplektide arv. Kogused muutuvad Enteriga või väljalt lahkudes."] =
            "Number of sets. Quantities update when you press Enter or leave the field.",
        ["Tühi machine_id / material_group tähendab 'kõikidele'. "] =
            "Blank machine_id / material_group applies to all. ",
        ["Täidetud väli overridib PricingService baaskiiruse tabeli."] =
            "An entered value overrides the PricingService base speed table.",
        ["Reegleid rakendatakse prioriteedi järgi (kõrgem = tähtsam). "] =
            "Rules apply in priority order (higher = more important). ",
        ["Salvesta kirjutatud kliendi nimi nimekirja."] = "Save the entered customer name to the list.",
        ["Pink"] = "Machine", ["Kiirus mm/min"] = "Speed mm/min",
        ["Kliki real et valida see masin kalkulatsiooniks"] = "Click a row to select this machine for calculation",
        ["  Sulge  "] = "  Close  ", ["+ Uus pakkumine"] = "+ New quote",
        ["Filter:"] = "Filter:", ["Nr"] = "No.", ["Klient"] = "Customer",
        ["Staatus"] = "Status", ["Detaile"] = "Parts", ["Kaal"] = "Weight",
        ["Pakkumise detail"] = "Quote details", ["Kalkulatsiooni audit logi"] = "Calculation audit log",
        ["Samm"] = "Step", ["Reegel"] = "Rule", ["Tulemus"] = "Result",
        ["Masin"] = "Machine", ["Imporditud detailid"] = "Imported parts",
        ["Muutused salvestatakse automaatselt"] = "Changes are saved automatically",
        ["ConfigData kaust:"] = "ConfigData folder:", ["1153+ materjali (Al, RV, MT)"] = "1153+ materials (Al, SS, steel)",
        ["Nestingu profiilid"] = "Nesting profiles",
        ["Materjali speed_factor rakendatakse lisaks."] = "Material speed_factor is applied as well.",
        ["Klaviatuurikiirteed"] = "Keyboard shortcuts",
        ["Salvesta projekt"] = "Save project", ["Ava projekt"] = "Open project",
        ["Eemalda valitud detail (Nesting)"] = "Remove selected part (Nesting)",
        ["laadimine..."] = "loading...", ["Mark"] = "Grade", ["Paksus mm"] = "Thickness mm",
        ["Kasumi marginaal %"] = "Profit margin %", ["Tabel pole imporditud"] = "Table not imported",
        ["Grupp"] = "Group", ["Gaas"] = "Gas", ["ainult leht"] = "sheet only",
        ["Peida torutabelid (m_isTubeLtt = 1)."] = "Hide tube tables (m_isTubeLtt = 1).",
        ["ainult meetriline"] = "metric only", ["Objektiiv"] = "Lens",
        ["Torge PCS"] = "Pierce PCS", ["Torge"] = "Pierce", ["Kiirendus"] = "Acceleration",
        ["Toru"] = "Tube", ["Vali rida tabelist"] = "Select a row in the table",
        ["Veerg"] = "Column", ["Kataloog"] = "Catalog", ["+ Lisa valitud"] = "+ Add selected",
        ["Nimetus"] = "Description", ["Aeg kokku:"] = "Total time:",
        ["Peamine esimesena"] = "Primary first", ["Suurim esimesena"] = "Largest first",
        ["Automaatne (kuni 5 min)"] = "Automatic (up to 5 min)",
        ["KASITSI DETAILID"] = "MANUAL PARTS", ["Impordi detailid kalkulatsioonilt."] =
            "Import parts from calculation.",
        ["Arvutan paigutust..."] = "Calculating layout...", ["Aeg: 0 s"] = "Time: 0 s",
        ["Logi: valmistun..."] = "Log: preparing...",
        ["Peata ja kasuta parimat"] = "Stop and keep best", ["Ava logikaust"] = "Open log folder",
        ["Paksus:"] = "Thickness:", ["Kiiruse faktor"] = "Speed factor",
        ["Lehe suurused"] = "Sheet sizes", ["Puhasta / teisenda"] = "Clean / convert",
        ["Perim mm"] = "Perimeter mm", ["Avadesse"] = "In holes",
        ["Hinnajaotus"] = "Price breakdown", ["Valitud osa"] = "Selected part",
        ["Kulumaterjalid"] = "Consumables", ["Marginaal"] = "Margin",
        ["Pierce aeg"] = "Pierce time", ["Tehnoloogia reegel"] = "Technology rule",
        ["Tehnoloogia tabelid"] = "Technology tables", ["Aktiivne"] = "Active",
        ["Masin ID"] = "Machine ID", ["Materjali mark"] = "Material grade",
        ["Pak. min"] = "Thickness min", ["Pak. max"] = "Thickness max",
        ["Valitud reegli muutmine"] = "Edit selected rule",
        ["Paksus min (mm)"] = "Thickness min (mm)", ["Paksus max (mm)"] = "Thickness max (mm)",
        ["Toru kalkulaator"] = "Tube calculator", ["Profiil"] = "Profile",
        ["Kanttoru"] = "Square tube", ["Laius (mm)"] = "Width (mm)",
        ["Seina paksus (mm)"] = "Wall thickness (mm)", ["Torupikkus (mm)"] = "Tube length (mm)",
        ["Arvutatud"] = "Calculated", ["Unwrap laius"] = "Unwrapped width",
        ["Kogu toru mass (kg)"] = "Total tube mass (kg)", ["Pikkus mm"] = "Length mm",
        ["Torude arv"] = "Number of tubes", ["Lae praegused detailid"] = "Load current parts",
        ["Ava SVGnest kaust"] = "Open SVGnest folder", ["Ava andmefail"] = "Open data file",
        ["Tootja"] = "Manufacturer", ["Torke aeg (s)"] = "Pierce time (s)",
        ["Seadistus (min)"] = "Setup (min)", ["Laud W mm"] = "Bed width mm",
        ["Laud H mm"] = "Bed height mm", ["Monitori kood"] = "Monitor code",
        ["Muuda masinat"] = "Edit machine", ["Vali masin tabelist"] = "Select a machine in the table",
        ["Monitori operatsioonikood"] = "Monitor operation code", ["Torkimisaeg s"] = "Pierce time s",
        ["Seadistus min"] = "Setup min", ["Kiirliikumine mm/min"] = "Rapid travel mm/min",
        ["LTT grupp"] = "LTT group", ["LTT gaas"] = "LTT gas", ["automaatne"] = "automatic",
        ["LTT objektiiv (tolli)"] = "LTT lens (inches)", ["Kontuuri lisaaeg s"] = "Extra contour time s",
        ["LTT aeg lubatud"] = "LTT time enabled", ["Masin on aktiivne"] = "Machine is active",
        ["Detaili nimetus"] = "Part name", ["Detail"] = "Part",
        ["Paksus (mm)"] = "Thickness (mm)", ["Perimeeter (mm)"] = "Perimeter (mm)",
        ["Tootmisversioon"] = "Production version", ["MaxRects algoritm"] = "MaxRects algorithm",
        ["Projekti haldus"] = "Project management", ["SQLite pakkumiste ajalugu"] = "SQLite quote history",
        ["Impordi DXF"] = "Import DXF", ["Vali materjal + masin"] = "Select material + machine",
        ["Arvuta hind"] = "Calculate price", ["Saada nestingusse"] = "Send to nesting",
        ["Nesting + Excel eksport"] = "Nesting + Excel export", ["Arendusplaan"] = "Development plan",
        ["Nesting vaade"] = "Nesting view", ["Rakenduse Logi"] = "Application log",
        ["Eesti"] = "Eesti", ["English"] = "English",
        ["Tühi väli: automaatne vahe paksuse järgi. 0 mm nõuab eraldi kinnitust."] =
            "Leave blank for automatic spacing based on thickness. 0 mm requires separate confirmation.",
        ["Logo valimata"] = "No logo selected",
        ["Viga"] = "Error", ["Tühi"] = "Empty", ["Puudub"] = "Missing",
        ["Salvestatud"] = "Saved", ["Kinnita kustutamine"] = "Confirm deletion",
        ["Kliendi salvestamine"] = "Save customer", ["Logi"] = "Log",
        ["Konfiguratsiooni viga"] = "Configuration error", ["Käivitamise viga"] = "Startup error",
        ["Ootamatu viga"] = "Unexpected error",
        ["Hoiatus"] = "Warning",
        ["Nestingu lehe parameetrid on vigased (punasega märgitud väljad); projekt salvestati seniste väärtustega."] =
            "The nesting sheet parameters are invalid (fields marked red); the project was saved with the previous values.",
        ["Serveris pole veel lõikeparameetreid. Laadi fail serverisse haldusskriptiga."] =
            "The server has no cutting parameters yet. Upload the file to the server with the admin script.",
        ["Uus projekt"] = "New project", ["Puuduvad valikud"] = "Missing selections",
        ["Puudub masin"] = "No machine selected", ["Detail puudub"] = "Missing part",
        ["Kontrolli detaile"] = "Check parts", ["Materjali hinnastamine"] = "Material pricing",
        ["Rakenda kõigile"] = "Apply to all", ["Osaline nesting"] = "Partial nesting",
        ["Vigane arv"] = "Invalid number", ["Eksporditud"] = "Exported",
        ["Masinate eksport"] = "Machine export", ["Logo lisamine"] = "Add logo",
        ["Sisestamisviga"] = "Input error", ["Valik puudub"] = "No selection",
        ["Laetud"] = "Loaded", ["DXF eksport"] = "DXF export",
        ["SVGnest eemaldatud"] = "SVGnest removed", ["Lõikeaeg ei ole LTT-st"] = "Cutting time unavailable from LTT",
        ["Lõikeparameetrite import"] = "Import cutting parameters",
        ["Impordi esmalt detailid."] = "Import parts first.",
        ["Pole midagi eksportida."] = "There is nothing to export.",
        ["Pole midagi salvestada."] = "There is nothing to save.",
        ["Vali esmalt detail."] = "Select a part first.",
        ["Vali esmalt masin."] = "Select a machine first.",
        ["Vali detail ja vajuta Arvuta."] = "Select a part and press Calculate.",
        ["Vali masin, materjal, mark ja paksus enne jätkamist."] =
            "Select machine, material, grade and thickness before continuing.",
        ["Võrdluseks on vaja vähemalt 2 masinat."] = "At least two machines are needed for comparison.",
        ["Kalkulatsiooni lehel pole detaile. Impordi esmalt DXF failid."] =
            "There are no parts in Calculation. Import DXF files first.",
        ["✓  Salvestatud edukalt!"] = "✓  Saved successfully!",
        ["Failis ei ole ühtegi andmerida."] = "The file contains no data rows.",
        ["Lisa esmalt lõigud!"] = "Add segments first!",
        ["Peida tollitabelid (materialStandard 1, nimevariant IA/AC/NC/OC, tollipaksused)."] =
            "Hide imperial tables (materialStandard 1, variants IA/AC/NC/OC, inch thicknesses).",
        ["Selle programmi csv-eksport (eraldaja ;, komakoht koma)."] =
            "This application's CSV export (semicolon separator, comma decimal separator).",
    };

    private static readonly (string Prefix, string Translation)[] LongHelp =
    {
        ("Klient/ettevõte, kellele kalkulatsioon", "Customer for the calculation. Select a saved customer or enter a new name."),
        ("Klient/ettevõte, kellele see kalkulatsioon", "Customer for this calculation and the Monitor export. Select or enter a customer."),
        ("Vali, kust programm kliendid", "Choose whether customers and cutting parameters come from the local computer or shared server."),
        ("Andmeallika vahetus jõustub", "The data source change takes effect after restarting the application."),
        ("Loeb CSV-faili", "Reads customer names from CSV and adds new customers without duplicates."),
        ("Uue kliendi nimi", "Enter a new customer's name and press Enter or Add."),
        ("Materjalide €/kg", "Edit material prices in the table and save the changes."),
        ("Lubatud pöördenurgad kõigile", "Allowed rotation angles for parts without a specific angle range."),
        ("Automaatne lõpetab kiiresti", "Automatic mode finishes quickly; longer times may improve the layout."),
        ("Sees: kõiki detaile tohib", "Enabled: all parts may be mirrored. Disabled: only individually permitted parts may be mirrored."),
        ("Kustuta valitud read materials.json-ist", "Remove selected obsolete or duplicate materials from materials.json."),
        ("Lõikegaas lõikeaja jaoks", "Cutting gas for the selected material and machine, stored with the project."),
        ("Nesting lehel on vaikimisi", "Show the direct CAD import shortcut on the nesting page."),
        ("Kui välja lülitatud, on kalkulatsiooni", "When disabled, prices are hidden from the calculation view."),
        ("Monitor ERP töökeskuse", "Monitor ERP work center code included in the XLSX export."),
        ("Lõikeaeg arvutatakse TruTopsi", "Cutting time uses the TruTops technology table when the machine is linked."),
        ("TruTopsi masinagrupp", "TruTops machine group, e.g. TC30, TC41 or TC44."),
        ("LTT tabeli võimsus", "Machine power in watts in the LTT table."),
        ("Eelistatud objektiiv", "Preferred lens when duplicate cutting parameter rows exist."),
        ("Iga nurk (suunamuutus", "Additional time for direction changes and contour starts/stops."),
        ("Lisaaeg iga kontuuri", "Additional seconds for each outer or inner contour."),
        ("Välja lülitatud: masin arvutab", "Disabled: cutting time is calculated using the previous calibration or technology rules."),
        ("TruTops LTT: auk on", "TruTops LTT: hole contour class based on thickness and hole size."),
        ("Kirjutatakse Monitor-ekspordi", "Company/customer name written to column H in the Monitor export."),
        ("SVGnest töötab lokaalselt", "SVGnest runs locally and opens a WebView2 window to test irregular nesting."),
        ("Kui välja lülitatud, on kalkulatsiooni", "When disabled, prices are hidden on the calculation page. Quantities, times and weights stay visible."),
        ("Uus masin: seaded kopeeritakse mallilt", "New machine: settings are copied from the template (the selected machine by default), the id and Monitor code derive from the name. It appears in the calculation immediately."),
        ("Eemaldab valitud masina machines.json-ist", "Removes the selected machine from machines.json (with confirmation, the old file is kept as a backup). The last machine cannot be removed."),
        ("machines.json: kontrollitakse ja asendatakse", "machines.json: the file is validated and replaced as a whole (the old file is kept as a backup). Masinagruppid.xlsx: updates the LTT link and TruTops data of existing machines; unmatched rows are not created."),
        ("Salvestab praeguse masinate loendi", "Saves the current machine list with all keys (including unknown ones) to a JSON file that can be imported on another computer."),
        ("Jüri tabel Masinagruppid.xlsx", "Masinagruppid.xlsx: Nimetus1 = TruTops machine, Nimetus2 = laser source (LTT power), Id = TruTops machine id, Gruppi id = LTT group. Descriptive only – the LTT group and power above compute the time."),
        ("Nt TruDisk 8000, TruFlow 5000", "E.g. TruDisk 8000, TruFlow 5000 – the number is the LTT power in watts."),
        ("Täisarv (nt 10053) või tühi.", "Integer (e.g. 10053) or blank."),
        ("Vaba märkus (machines.json", "Free note (machines.json \"notes\"), e.g. \"check\" – the hourly rate was copied, not confirmed."),
        ("Nimi peab olema kordumatu", "The name must be unique; the Monitor operation code derives from the name (e.g. Gaas → GAAS) and can be changed on the Machines page."),
        ("Tunnimäär, ajad, laud, LTT seos ja muud", "Hourly rate, times, bed, LTT link and other keys are copied from this machine."),
        ("Tunnimäär, ajad, laud ja LTT seos kopeeritakse", "Hourly rate, times, bed and LTT link are copied from the template and the machine gets the note \"check\". TruTops machine and laser stay blank – fill them on the Machines page or import Masinagruppid.xlsx. The machine appears in the calculation immediately."),
        ("Kontrollib faili (JSON-objekt, vahemikud)", "Validates the file (JSON object, ranges) and replaces ConfigData/settings.json; the old file is kept as a backup. Unknown keys are preserved."),
        ("Salvestab praegused seaded kõigi võtmetega", "Saves the current settings with all keys (including unknown ones) to a JSON file that can be imported on another computer."),
    };

    private static readonly (string Prefix, string Translation)[] MessagePrefixes =
    {
        ("Ootamatu viga. Rakendus jätkab tööd, kuid viimane toiming võib olla pooleli.\n\n",
         "Unexpected error. The application keeps running, but the last action may be incomplete.\n\n"),
        ("Eksport ebaõnnestus:", "Export failed:"), ("Import ebaõnnestus:", "Import failed:"),
        ("DXF eksport ebaõnnestus:", "DXF export failed:"), ("PDF eksport ebaõnnestus:", "PDF export failed:"),
        ("Salvestamine ebaõnnestus:", "Saving failed:"), ("Salvestamine ebaonnestus:", "Saving failed:"),
        ("Avamine ebaonnestus:", "Opening failed:"), ("Faili lugemine ebaõnnestus:", "File reading failed:"),
        ("Faili ei leitud:", "File not found:"), ("Kausta avamine ebaõnnestus:", "Could not open folder:"),
        ("Ühendus ebaõnnestus:", "Connection failed:"), ("Viga:", "Error:"),
        ("Eksporditud:", "Exported:"), ("Eksporditud ", "Exported "),
        ("Imporditud ", "Imported "), ("Kustuta reegel ", "Delete rule "),
        ("Kustuta pakkumine ", "Delete quote "), ("Asendada olemasolev masinate nimekiri ",
            "Replace the existing machine list with "),
        ("Tehnoloogiate import", "Technology import"), ("Masinate import", "Machine import"),
        ("Masinagruppide import", "Machine group import"), ("Seadete import", "Settings import"),
        ("Faili ei imporditud – praegune", "The file was not imported – the current"),
        ("Faili asendamine ebaõnnestus", "Replacing the file failed"),
        ("Masina lisamine ebaõnnestus:", "Adding the machine failed:"), ("Eemaldamine ebaõnnestus:", "Removal failed:"),
        ("Eemaldada masin machines.json-ist?", "Remove the machine from machines.json?"),
        ("Vali enne eemaldamist masin tabelist.", "Select a machine in the table before removing."),
        ("Viimast masinat ei saa eemaldada", "The last machine cannot be removed"),
        ("Serverist värskendamine ebaõnnestus:", "Could not refresh from server:"),
        ("Tabeli salvestamine ebaõnnestus:", "Could not save table:"),
        ("Kustutamine ebaõnnestus:", "Deletion failed:"),
        ("Klienti ei salvestatud:", "Could not save customer:"),
        ("Excel eksport ebaõnnestus:", "Excel export failed:"),
        ("Technologies.json laadimisviga:", "Could not load technologies.json:"),
        ("Asendada ", "Replace "), ("Kustutada ", "Delete "),
        ("Rakenda lisatööd kõigile ", "Apply additional operations to all "),
        ("Pakkumine ", "Quote "), ("Optimeerimistulemus:", "Optimization result:"),
        ("Konfiguratsiooni laadimine ebaonnestus.", "Configuration could not be loaded."),
    };

    public static string Translate(string value, string? language)
    {
        if (language != "en") return value;
        if (English.TryGetValue(value, out var translated)) return translated;
        if (Extra2716.TryGetValue(value, out var extra)) return extra;
        foreach (var (prefix, translation) in Prefixes2716)
            if (value.StartsWith(prefix, StringComparison.Ordinal)) return translation + value[prefix.Length..];
        foreach (var (prefix, translation) in MessagePrefixes)
            if (value.StartsWith(prefix, StringComparison.Ordinal))
                return translation + value[prefix.Length..];
        foreach (var (prefix, help) in LongHelp)
            if (value.StartsWith(prefix, StringComparison.Ordinal)) return help;
        return value;
    }

    public static void Apply(DependencyObject root, string? language)
    {
        void Property(DependencyObject target, DependencyProperty dp, string key)
        {
            if (BindingOperations.IsDataBound(target, dp)) return;
            // Named status/value fields are updated by their pages; do not cache stale runtime values.
            if (target is FrameworkElement element &&
                (element.Name.StartsWith("Txt", StringComparison.Ordinal) || element.Name == "PageTitleText"
                 || element.Name == "BrandNameText" || element.Name == "BrandTitle")) return;
            if (target.GetValue(dp) is not string value) return;
            var saved = Original.GetValue(target, static _ => new Source()).Values;
            if (!saved.TryGetValue(key, out string? source))
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                saved[key] = source = value;
            }
            string translated = Translate(source, language);
            if (value != translated) target.SetValue(dp, translated);
        }
        void Visit(DependencyObject node)
        {
            if (node is global::FinestSteelCalculator.App.Wpf.Views.Settings.CutTimeHumanFactorTab timeTab)
                timeTab.RefreshTimeAdjustmentLanguage(language);
            if (node is TextBlock) Property(node, TextBlock.TextProperty, "text");
            if (node is ContentControl) Property(node, ContentControl.ContentProperty, "content");
            if (node is HeaderedContentControl) Property(node, HeaderedContentControl.HeaderProperty, "header");
            if (node is HeaderedItemsControl) Property(node, HeaderedItemsControl.HeaderProperty, "header");
            if (node is FrameworkElement) Property(node, FrameworkElement.ToolTipProperty, "tooltip");
            if (node is Window window && window is not global::FinestSteelCalculator.App.Wpf.MainWindow) Property(window, Window.TitleProperty, "title");
            if (node is DataGrid grid)
                foreach (var col in grid.Columns) Property(col, DataGridColumn.HeaderProperty, "column");
            if (node is ItemsControl list)
                foreach (var item in list.Items.OfType<DependencyObject>()) Visit(item);
            int children = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < children; i++) Visit(VisualTreeHelper.GetChild(node, i));
        }
        Visit(root);
    }

    // 2.7.16: tõlked osafailidest UiLanguage.<Rühm>2716.cs – staatilised väljad English2716* (Dictionary<string,string>)
    // ja Prefixes2716* ((string Prefix, string Translation)[]). Nii ei muuda paralleelsed rühmad seda faili.
    // 2.7.17: sama register leiab ka järgmiste versioonide osafailid (UiLanguage.Perf2717.cs: English2717*, Prefixes2717*) –
    // välja nimi algab „English27” / „Prefixes27”.
    private static Dictionary<string, string>? _extra2716;
    private static (string Prefix, string Translation)[]? _prefixes2716;
    private static Dictionary<string, string> Extra2716 => _extra2716 ??= typeof(UiLanguage)
        .GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
        .Where(f => f.Name.StartsWith("English27", StringComparison.Ordinal) && f.FieldType == typeof(Dictionary<string, string>))
        .SelectMany(f => (Dictionary<string, string>)f.GetValue(null)!)
        .GroupBy(kv => kv.Key, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
    private static (string Prefix, string Translation)[] Prefixes2716 => _prefixes2716 ??= typeof(UiLanguage)
        .GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
        .Where(f => f.Name.StartsWith("Prefixes27", StringComparison.Ordinal) && f.FieldType == typeof((string, string)[]))
        .SelectMany(f => ((string Prefix, string Translation)[])f.GetValue(null)!)
        .ToArray();
}
