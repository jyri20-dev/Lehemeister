using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// TruTops LTT tabeli failid.
///   .rpt  — SQL Serveri "results to text" eksport: UTF-8 BOM, CRLF; 1. rida veerunimed laiusesse polsterdatud,
///           2. rida kriipsujooned (jooksu pikkus = veeru laius, üks tühik vahel), siis andmeread (viimase veeru
///           polsterdus on ära lõigatud, seega loetakse iga veergu kuni rea lõpuni), lõpus tühi rida,
///           "(N rows affected)" ja "Completion time: …". Komakoht on koma; -1 / -1000 / NULL = määramata.
///   .xlsx — leht "LTT" (1. rida veerunimed, kõik lahtrid tekstina, et "0,5" jääks "0,5") + leht "Info" (päritolu, laiused).
///   .csv  — UTF-8 BOM, eraldaja ';', väärtused nagu failis (koma komakohaks).
/// Veerud tuvastatakse nime järgi, seega veergude järjekord võib erineda; tüübitud read ehitab
/// <see cref="CuttingParameterRow.FromRaw"/>.
/// </summary>
public static class CuttingParameterFile
{
    public const string SheetName = "LTT";
    public const string InfoSheetName = "Info";

    // ── .rpt ─────────────────────────────────────────────────────────────────

    public static CuttingParameterTable ParseFile(string path)
    {
        var text = File.ReadAllText(path, new UTF8Encoding(false));
        var table = Parse(text);
        table.SourceFile = Path.GetFileName(path);
        table.SourceBytes = new FileInfo(path).Length;
        return table;
    }

    public static CuttingParameterTable Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException("LTT fail on tühi.");
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
            lines[i] = lines[i].TrimEnd('\r');
        if (lines[0].Length > 0 && lines[0][0] == '﻿') lines[0] = lines[0][1..];
        if (lines.Length < 2)
            throw new InvalidDataException("LTT failis puudub päis või kriipsurida.");

        // Laiused kriipsurealt: iga jooks '-' on üks veerg, veergude vahel täpselt üks tühik.
        var widths = new List<int>();
        int pos = 0;
        string dash = lines[1];
        while (pos < dash.Length)
        {
            if (dash[pos] != '-')
                throw new InvalidDataException($"LTT faili 2. rida ei ole kriipsurida (märk '{dash[pos]}' kohal {pos + 1}).");
            int start = pos;
            while (pos < dash.Length && dash[pos] == '-') pos++;
            widths.Add(pos - start);
            if (pos < dash.Length)
            {
                if (dash[pos] != ' ')
                    throw new InvalidDataException("LTT faili kriipsureal peab veergude vahel olema üks tühik.");
                pos++;
            }
        }
        if (widths.Count == 0)
            throw new InvalidDataException("LTT faili kriipsurida on tühi.");
        var starts = Starts(widths);
        var names = Slice(lines[0], starts, widths);
        if (names.Any(n => n.Length == 0))
            throw new InvalidDataException("LTT faili päises on nimeta veerg.");

        var rows = new List<string[]>();
        for (int i = 2; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0 || line[0] == '(' || line.StartsWith("Completion time", StringComparison.OrdinalIgnoreCase))
                break;
            rows.Add(Slice(line, starts, widths));
        }

        var table = new CuttingParameterTable
        {
            ColumnNames = names,
            ColumnWidths = widths.ToArray(),
            ImportedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        };
        table.RebuildRows(rows);
        table.Fingerprint = Fingerprint(table);
        return table;
    }

    /// <summary>Kirjutab tabeli samas paigutuses nagu TruTopsi eksport (päis, kriipsud, read laiustesse, lõpurida).
    /// FinEsti lisaveerud (fs_*, LST-import) jäetakse välja – TruTopsi failis neid ei ole.</summary>
    public static void WriteRpt(CuttingParameterTable table, string path)
    {
        var sb = new StringBuilder();
        var cols = ExportColumns(table);
        var allWidths = EffectiveWidths(table);
        var widths = cols.Select(c => allWidths[c]).ToArray();
        sb.Append(PadLine(Pick(table.ColumnNames, cols), widths, trimEnd: false)).Append("\r\n");
        sb.Append(string.Join(" ", widths.Select(w => new string('-', w)))).Append("\r\n");
        foreach (var row in table.Rows)
            sb.Append(PadLine(Pick(row.Raw, cols), widths, trimEnd: true)).Append("\r\n");
        sb.Append("\r\n");
        sb.Append('(').Append(table.Rows.Count.ToString(CultureInfo.InvariantCulture)).Append(" rows affected)\r\n");
        sb.Append("\r\n\r\n");
        sb.Append("Completion time: ").Append(DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture)).Append("\r\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    // ── .xlsx ────────────────────────────────────────────────────────────────

    public static void WriteXlsx(CuttingParameterTable table, string path)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(SheetName);
        // fs_* lisaveerud (LST-import) jäetakse välja.
        var colIdx = ExportColumns(table);
        int cols = colIdx.Length;
        for (int c = 0; c < cols; c++)
            ws.Cell(1, c + 1).SetValue(table.ColumnNames[colIdx[c]]);
        ws.Row(1).Style.Font.Bold = true;
        // Kõik lahtrid tekstina: "0,5" ei tohi muutuda arvuks 0,5 ega 5.
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var raw = table.Rows[r].Raw;
            for (int c = 0; c < cols && colIdx[c] < raw.Length; c++)
            {
                var cell = ws.Cell(r + 2, c + 1);
                cell.Style.NumberFormat.Format = "@";
                cell.SetValue(raw[colIdx[c]]);
            }
        }
        ws.SheetView.FreezeRows(1);

        var info = wb.Worksheets.Add(InfoSheetName);
        int i = 1;
        void Put(string key, string value) { info.Cell(i, 1).SetValue(key); info.Cell(i, 2).SetValue(value); i++; }
        Put("source_file", table.SourceFile);
        Put("source_bytes", table.SourceBytes.ToString(CultureInfo.InvariantCulture));
        Put("imported", table.ImportedAt);
        Put("row_count", table.Rows.Count.ToString(CultureInfo.InvariantCulture));
        Put("fingerprint", table.Fingerprint);
        var allWidths = EffectiveWidths(table);
        Put("widths", string.Join(";", colIdx.Select(c => allWidths[c])));
        Put("exported", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
        info.Column(1).Width = 16; info.Column(2).Width = 60;
        wb.SaveAs(path);
    }

    public static CuttingParameterTable ReadXlsx(string path)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.FirstOrDefault(s => string.Equals(s.Name, SheetName, StringComparison.OrdinalIgnoreCase))
                 ?? wb.Worksheets.FirstOrDefault(s => !string.Equals(s.Name, InfoSheetName, StringComparison.OrdinalIgnoreCase))
                 ?? throw new InvalidDataException("xlsx-failis puudub leht „LTT”.");
        int lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        int lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        if (lastCol == 0 || lastRow < 1)
            throw new InvalidDataException("xlsx-failis puudub veerunimede rida.");
        var names = new List<string>();
        for (int c = 1; c <= lastCol; c++)
        {
            var n = CellText(ws.Cell(1, c)).Trim();
            if (n.Length == 0) break;
            names.Add(n);
        }
        if (names.Count == 0)
            throw new InvalidDataException("xlsx-failis puudub veerunimede rida.");
        var rows = new List<string[]>();
        for (int r = 2; r <= lastRow; r++)
        {
            var raw = new string[names.Count];
            bool any = false;
            for (int c = 0; c < names.Count; c++)
            {
                raw[c] = CellText(ws.Cell(r, c + 1)).Trim();
                any |= raw[c].Length > 0;
            }
            if (!any) continue;
            rows.Add(raw);
        }

        var table = new CuttingParameterTable
        {
            ColumnNames = names.ToArray(),
            SourceFile = Path.GetFileName(path),
            SourceBytes = new FileInfo(path).Length,
            ImportedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        };
        var info = wb.Worksheets.FirstOrDefault(s => string.Equals(s.Name, InfoSheetName, StringComparison.OrdinalIgnoreCase));
        if (info != null)
        {
            foreach (var row in info.RowsUsed())
            {
                string key = CellText(row.Cell(1)).Trim(), value = CellText(row.Cell(2)).Trim();
                if (key == "widths")
                {
                    var w = value.Split(';', StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : 0).ToArray();
                    if (w.Length == names.Count && w.All(x => x > 0)) table.ColumnWidths = w;
                }
            }
        }
        if (table.ColumnWidths.Length != names.Count)
            table.ColumnWidths = Array.Empty<int>();
        table.RebuildRows(rows);
        table.ColumnWidths = EffectiveWidths(table);
        table.Fingerprint = Fingerprint(table);
        return table;
    }

    // ── .csv ─────────────────────────────────────────────────────────────────

    public static void WriteCsv(CuttingParameterTable table, string path)
    {
        var sb = new StringBuilder();
        var cols = ExportColumns(table);
        sb.Append(string.Join(";", Pick(table.ColumnNames, cols))).Append("\r\n");
        foreach (var row in table.Rows)
            sb.Append(string.Join(";", Pick(row.Raw, cols))).Append("\r\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public static CuttingParameterTable ReadCsv(string path)
    {
        var lines = File.ReadAllLines(path, new UTF8Encoding(false));
        if (lines.Length == 0)
            throw new InvalidDataException("CSV fail on tühi.");
        var header = lines[0].TrimStart('﻿');
        char sep = header.Contains(';') ? ';' : header.Contains('\t') ? '\t' : ';';
        var names = header.Split(sep).Select(s => s.Trim()).ToArray();
        if (names.Length == 0 || names.Any(n => n.Length == 0))
            throw new InvalidDataException("CSV päises on nimeta veerg.");
        var rows = new List<string[]>();
        foreach (var line in lines.Skip(1))
        {
            if (line.Trim().Length == 0) continue;
            var parts = line.Split(sep);
            var raw = new string[names.Length];
            for (int c = 0; c < names.Length; c++)
                raw[c] = c < parts.Length ? parts[c].Trim() : string.Empty;
            rows.Add(raw);
        }
        var table = new CuttingParameterTable
        {
            ColumnNames = names,
            SourceFile = Path.GetFileName(path),
            SourceBytes = new FileInfo(path).Length,
            ImportedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        };
        table.RebuildRows(rows);
        table.ColumnWidths = EffectiveWidths(table);
        table.Fingerprint = Fingerprint(table);
        return table;
    }

    /// <summary>Loeb faili laiendi järgi (.rpt / .txt fikseeritud laius, .xlsx, .csv).</summary>
    public static CuttingParameterTable Read(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => ReadXlsx(path),
            ".csv" => ReadCsv(path),
            _ => ParseFile(path),
        };
    }

    // ── Abi ──────────────────────────────────────────────────────────────────

    /// <summary>Ridade sisu räsi (veerunimed + kõik toorväärtused), 12 heksamärki.</summary>
    public static string Fingerprint(CuttingParameterTable table) => table.ComputeFingerprint();

    /// <summary>Veerulaiused .rpt paigutuseks: failist loetud, või vähemalt nime ja pikima väärtuse laius.</summary>
    public static int[] EffectiveWidths(CuttingParameterTable table)
    {
        int cols = table.ColumnNames.Length;
        var widths = new int[cols];
        for (int c = 0; c < cols; c++)
        {
            int w = c < table.ColumnWidths.Length ? table.ColumnWidths[c] : 0;
            w = Math.Max(w, table.ColumnNames[c].Length);
            foreach (var row in table.Rows)
                if (c < row.Raw.Length && row.Raw[c].Length > w) w = row.Raw[c].Length;
            widths[c] = Math.Max(1, w);
        }
        return widths;
    }

    /// <summary>Eksporditavate veergude indeksid: kõik peale FinEsti fs_* lisaveergude (<see cref="CuttingParameterTable.IsExtraColumn"/>).
    /// Ilma lisaveergudeta tabelil kõik veerud samas järjekorras (väljund baidihaaval nagu enne).</summary>
    public static int[] ExportColumns(CuttingParameterTable table)
        => Enumerable.Range(0, table.ColumnNames.Length).Where(i => !CuttingParameterTable.IsExtraColumn(table.ColumnNames[i])).ToArray();

    /// <summary>Väärtused veeruindeksite järgi; lühemast reast tühi.</summary>
    private static string[] Pick(string[] values, int[] cols)
        => cols.Select(c => c < values.Length ? values[c] : string.Empty).ToArray();

    private static int[] Starts(List<int> widths)
    {
        var starts = new int[widths.Count];
        int pos = 0;
        for (int i = 0; i < widths.Count; i++) { starts[i] = pos; pos += widths[i] + 1; }
        return starts;
    }

    /// <summary>Lõikab rea veergudeks; lühemast reast (viimase veeru polsterdus puudub) tulevad tühjad väärtused.</summary>
    private static string[] Slice(string line, int[] starts, List<int> widths)
    {
        var values = new string[starts.Length];
        for (int i = 0; i < starts.Length; i++)
        {
            int a = starts[i];
            if (a >= line.Length) { values[i] = string.Empty; continue; }
            int b = Math.Min(a + widths[i], line.Length);
            values[i] = line[a..b].Trim();
        }
        return values;
    }

    private static string PadLine(string[] values, int[] widths, bool trimEnd)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < widths.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            string v = i < values.Length ? values[i] : string.Empty;
            sb.Append(v.PadRight(widths[i]));
        }
        return trimEnd ? sb.ToString().TrimEnd() : sb.ToString();
    }

    /// <summary>Lahtri tekst failikujul: arvuks muutunud lahter ("0,5" → 0.5 Excelis) saab koma tagasi.</summary>
    private static string CellText(IXLCell cell)
    {
        if (cell.DataType == XLDataType.Number)
            return cell.GetDouble().ToString("0.############", CultureInfo.InvariantCulture).Replace('.', ',');
        return cell.GetString();
    }
}
