using System.Globalization;
using ClosedXML.Excel;

namespace FinestSteelCalculator.Infrastructure.Integrations;

/// <summary>Monitori xlsx-ist loetud Pistiku sisend ja failis olev kliendi nimi (veerg H).</summary>
/// <param name="MayHoldSheetWeights">Fail on Calculaatori kujuga (iga leherea C = 1), aga ilma 2.7.37 märgiseta:
/// see võib olla Calculaatori vanem fail (kuni 2.7.36), mille veerus B on lehe kaal kg, mitte praak %. Kutsuja küsib enne avamist üle.</param>
public sealed record PistikExcelFile(PistikInput Input, string CustomerName, bool MayHoldSheetWeights = false);

/// <summary>
/// 2.7.37 (Jüri 26.12.2026, TruTops Calculate'i näidisfail: „siin näidis, kas siin saad andmed”): loeb Monitori xlsx-i (leht „Table p. 1”
/// või faili esimene leht) Pistiku sisendiks täpselt nii, nagu endine pistik seda luges – TruTops Calculate'i ja Calculaatori
/// kirjutatud fail käivad mõlemad:
/// <list type="bullet">
/// <item>rida, mille A algab „Part group”: A = „Part group : {töökeskus} / {materjal}”, B = praak %, C = lehtede (tsüklite) arv;</item>
/// <item>muu rida, mille A ei ole tühi: A detaili nimi, B „{nr} / Operation: {töökeskus}”, D tükiaeg min, E materjal, F netokaal kg,
///   G kogus, H kliendi nimi (veerg C = aeg kokku ei lähe arvutusse – seadistusaja arvutab Pistik);</item>
/// <item>lugemine lõpeb esimesel real, mille A on tühi.</item>
/// </list>
/// Arvud võivad olla teksti või arvuna, koma või punktiga. Vigane rida on viga koos rea numbriga (<see cref="InvalidDataException"/>).
/// </summary>
public static class PistikExcel
{
    public const string SheetName = "Table p. 1";

    public static PistikExcelFile Read(string path)
    {
        // Fail võib olla Excelis lahti: loetakse jagatud ligipääsuga koopia mälust.
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            memory.Position = 0;
            using var book = new XLWorkbook(memory);
            return ReadWorkbook(book);
        }
        catch (Exception ex) when (ex is not (InvalidDataException or IOException or UnauthorizedAccessException or OutOfMemoryException))
        {
            // ClosedXML-i ja OpenXML-i vead (vigane või parooliga fail, valemi viga): üks selge teade, mitte ootamatu erind.
            throw new InvalidDataException("Fail ei ole loetav Exceli (.xlsx) fail: " + ex.Message, ex);
        }
    }

    public static PistikExcelFile ReadWorkbook(IXLWorkbook book)
    {
        ArgumentNullException.ThrowIfNull(book);
        var sheet = book.Worksheets.FirstOrDefault(w => w.Name == SheetName) ?? book.Worksheets.FirstOrDefault()
            ?? throw new InvalidDataException("Failis ei ole ühtegi lehte.");
        var input = new PistikInput();
        var customers = new List<string>();
        int last = sheet.LastRowUsed()?.RowNumber() ?? 0;
        for (int r = 1; r <= last; r++)
        {
            string a = Text(sheet, r, 1);
            if (a.Length == 0)
            {
                // Nagu endine pistik: tühi rida lõpetab. Kui allpool on veel ridu, öeldakse seda.
                if (Enumerable.Range(r + 1, Math.Max(0, last - r)).Any(x => Text(sheet, x, 1).Length > 0))
                    input.Notes.Add($"Rida {r} on tühi: lugemine lõppes seal ja allpool olevad read jäid välja.");
                break;
            }
            if (a.StartsWith("Part group", StringComparison.Ordinal))
            {
                int colon = a.IndexOf(':');
                string[] parts = colon < 0 ? Array.Empty<string>() : a[(colon + 1)..].Split('/');
                if (parts.Length < 2 || parts[0].Trim().Length == 0 || parts[1].Trim().Length == 0)
                    throw new InvalidDataException($"Rida {r}: „Part group” rida peab olema kujul „Part group : TÖÖKESKUS / materjal” ({a}).");
                // Materjali nimes võib olla kaldkriips: kõik pärast esimest kaldkriipsu on materjal.
                string material = string.Join("/", parts.Skip(1)).Trim();
                input.Groups.Add(new PistikGroup(parts[0].Trim(), material, Number(sheet, r, 2, "praak %"), Number(sheet, r, 3, "lehtede arv")));
                continue;
            }
            string operation = Text(sheet, r, 2);
            int slash = operation.IndexOf('/');
            int marker = operation.IndexOf("Operation:", StringComparison.Ordinal);
            if (slash <= 0 || marker < slash || !int.TryParse(operation[..slash].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                || operation[(marker + 10)..].Trim().Length == 0)
                throw new InvalidDataException($"Rida {r}: veerg B peab olema kujul „10 / Operation: TÖÖKESKUS” ({operation}).");
            string material2 = Text(sheet, r, 5);
            if (material2.Length == 0) throw new InvalidDataException($"Rida {r}: veerus E puudub materjal.");
            double net = Number(sheet, r, 6, "netokaal");
            if (net == 0)
            {
                // Endine pistik: kaal 0 → 0,01 (alla 5 g detail on failis 0,00).
                net = 0.01;
                string light = $"Detail „{a}”: failis on kaal 0 – Monitori läheb 0,01 kg.";
                if (!input.Notes.Contains(light)) input.Notes.Add(light);
            }
            input.Rows.Add(new PistikRow(a, number, operation[(marker + 10)..].Trim(), Number(sheet, r, 4, "tükiaeg", emptyIsZero: true), material2,
                net, Number(sheet, r, 7, "kogus")));
            string customer = Text(sheet, r, 8);
            if (customer.Length > 0 && !customers.Contains(customer, StringComparer.Ordinal)) customers.Add(customer);
        }
        if (input.Rows.Count == 0) throw new InvalidDataException("Failis ei ole ühtegi detailirida (leht „Table p. 1”).");
        if (customers.Count > 1)
            input.Notes.Add($"Failis on mitu kliendi nime ({string.Join(", ", customers)}) – kõik detailid lähevad aknas valitud kliendile.");
        var inv = CultureInfo.InvariantCulture;
        foreach (var key in input.Groups.GroupBy(g => (g.WorkCenter, g.Material)))
        {
            double cycles = key.Sum(g => g.Cycles);
            double scrap = cycles > 0 ? key.Sum(g => g.ScrapPercent * g.Cycles) / cycles : 0;
            if (scrap > Services.MonitorSheetWriter.HighScrapPercent)
                input.Notes.Add($"{key.Key.WorkCenter} / {key.Key.Material}: failis on praak {scrap.ToString("0.#", inv)} % – nii palju läheb detailide materjaliridadele.");
        }
        bool marked = book.CustomProperties.Any(p => p.Name == Services.MonitorSheetWriter.ScrapMarkerName);
        // Calculaatori fail kirjutab iga füüsilise lehe omale reale (C = 1). Vanemas failis (kuni 2.7.36) on B iga lehe kaal – eri suurusega
        // lehtedel eri arv –, seega B võrdsust ei nõuta: märgiseta fail, kus kõik C = 1, küsitakse üle (ka TruTopsi fail, kus iga paigutus on üks leht).
        bool calculaatorShape = input.Groups.Count > 0 && input.Groups.All(g => g.Cycles == 1);
        bool maybeWeights = !marked && calculaatorShape;
        if (maybeWeights)
            input.Notes.Insert(0, "TÄHELEPANU: kui see fail on tehtud Calculaatori versiooniga kuni 2.7.36, on veerus B lehe kaal kg, mitte praak % – siis tee fail uuesti ja ära seda saada. TruTops Calculate'i failis on veerg B praak %.");
        return new PistikExcelFile(input, customers.FirstOrDefault() ?? "", maybeWeights);
    }

    private static string Text(IXLWorksheet sheet, int row, int column)
    {
        var cell = sheet.Cell(row, column);
        if (cell.IsEmpty()) return "";
        // Arvuna salvestatud nimi või materjal („350”, „1.5”) loetakse arvuna ilma lokaadi vorminguta, mitte „1,5” või teadusliku kujuna.
        if (cell.DataType == XLDataType.Number) return cell.GetDouble().ToString("0.############", CultureInfo.InvariantCulture);
        return cell.GetFormattedString().Trim();
    }

    private static double Number(IXLWorksheet sheet, int row, int column, string what, bool emptyIsZero = false)
    {
        var cell = sheet.Cell(row, column);
        if (cell.IsEmpty() && emptyIsZero) return 0;
        if (cell.DataType == XLDataType.Number) return cell.GetDouble();
        string raw = cell.IsEmpty() ? "" : cell.GetString().Trim();
        // „1.000” või „12.345,678” kujul teksti ei saa üheselt lugeda (1 või 1000): TruTops ja Calculaator kirjutavad 2 kohta pärast koma – parem viga kui vaikne vale arv.
        if (System.Text.RegularExpressions.Regex.IsMatch(raw, @"^[1-9]\d{0,2}([.,]\d{3})+$"))
            throw new InvalidDataException($"Rida {row}: {what} „{raw}” võib olla tuhandeeraldajaga arv – kirjuta see ilma eraldajata ({XLHelper.GetColumnLetterFromNumber(column)}{row}).");
        string text = raw.Replace(',', '.');
        if (text.Length == 0 && emptyIsZero) return 0;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || double.IsNaN(value) || double.IsInfinity(value))
            throw new InvalidDataException($"Rida {row}: {what} ei ole arv ({XLHelper.GetColumnLetterFromNumber(column)}{row} = „{cell.GetString()}”).");
        return value;
    }
}
