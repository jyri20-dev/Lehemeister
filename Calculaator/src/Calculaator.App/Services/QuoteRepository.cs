using FinestSteelCalculator.Core.Services;
using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.App.Wpf.Services;

public partial class QuoteRecord
{
    public int QuoteId { get; set; }
    public string QuoteNumber { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string MachineId { get; set; } = "";
    public string MaterialKey { get; set; } = "";
    public string Status { get; set; } = "draft";
    public double TotalEur { get; set; }
    public double TotalKg { get; set; }
    /// <summary>Lõikeaeg kokku (Σ rea lõikeaeg × kogus) – veerg <c>total_min</c>, jääb lõikeajaks (ühilduvus 2.7.15-ga).</summary>
    public double TotalMin { get; set; }
    public string Notes { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public List<QuoteRowRecord> Rows { get; set; } = new();

    // ── 2.7.16: töö koguaeg (w2-total-ui, spetsifikatsioon ptk 3); null = vana rida (veerg puudus või pakkumine ilma masinata) ──
    /// <summary>Masinaaeg min (<c>JobTimeBreakdown.MachineMin</c>: lõikeaeg + lehe tsükkel + detailidevaheline + seadistus).</summary>
    public double? MachineMin { get; set; }
    /// <summary>Inimfaktor min (<c>JobTimeBreakdown.HumanMin</c>, Σ τ).</summary>
    public double? HumanMin { get; set; }
    /// <summary>Töö koguaeg min (<c>JobTimeBreakdown.TotalMin</c> = masinaaeg + inimfaktor).</summary>
    public double? JobMin { get; set; }
    /// <summary>Jaotus JSON-ina (<see cref="QuoteTimeBreakdown"/>): masina read ja tegevused Jüri järjekorras; tühi = puudub.</summary>
    public string TimeBreakdownJson { get; set; } = "";
    /// <summary>Valitud masina lõikeaja profiil salvestamise hetkel: „2.7.16” või „2.7.15” (<c>CutTimeProfile.ProfileOf</c>); tühi = teadmata.</summary>
    public string CutTimeModel { get; set; } = "";

    // UI kuvamise omadused
    public string StatusLabel => Status switch
    {
        "draft" => "Mustand",
        "sent" => "Saadetud",
        "accepted" => "Aktsepteeritud",
        "rejected" => "Tagasi lükatud",
        _ => Status
    };
    public string TotalEurStr => $"{TotalEur:0.00} €";
    public string TotalKgStr => $"{TotalKg:0.00} kg";
    public string TotalMinStr => $"{TotalMin:0.0} min";
    public string MachineMinStr => Minutes(MachineMin);
    public string HumanMinStr => Minutes(HumanMin);
    public string JobMinStr => Minutes(JobMin);
    /// <summary>Andmebaasis on aeg UTC (datetime('now')), ekraanil arvuti kohalik aeg.</summary>
    public string DateStr => string.IsNullOrEmpty(CreatedAt) ? "" :
        DateTimeOffset.TryParse(CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : CreatedAt;

    /// <summary>„12,3 min”; puuduv aeg (vana rida) „—”.</summary>
    private static string Minutes(double? value) => value is double v && double.IsFinite(v) ? $"{v:0.0} min" : "—";

    /// <summary>Jaotus JSON-ist (tühi või vigane → null).</summary>
    public QuoteTimeBreakdown? TimeBreakdown => QuoteTimeBreakdown.Parse(TimeBreakdownJson);
}

public class QuoteRowRecord
{
    public string Name { get; set; } = "";
    public double Width { get; set; }
    public double Height { get; set; }
    public double Thickness { get; set; }
    public int Quantity { get; set; }
    public double Area { get; set; }
    public double Perimeter { get; set; }
    public string MaterialKey { get; set; } = "";
    public double UnitPrice { get; set; }
    public double TotalPrice { get; set; }
    public double CutTimeMin { get; set; }
    public double WeightKg { get; set; }

    // ── Kiri p 1.1: mitme partiiga pakkumine – rea partii (1…N) ja selle valikud, et pakkumise avamine taastaks partiid.
    //    Ühe partiiga pakkumises jäävad vaikeväärtuseks ega lähe JSON-i (rows_json on sama mis varem). ──
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Batch { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? MachineId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? CutGas { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? WorkPlanName { get; set; }
    /// <summary>Partii materjal (materjalide tabeli võti); rea <see cref="MaterialKey"/> võib STEP/BOX-real erineda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? BatchMaterialKey { get; set; }
    /// <summary>Partii paksuse valik; null = valimata (read hoiavad oma paksust).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double? BatchThicknessMm { get; set; }
    /// <summary>2.7.33: detail tervikuna (torgete arv, kontuurid, operatsioonid), pakitult (<see cref="QuotePart"/>); null = varem salvestatud pakkumine.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Part { get; set; }
}

/// <summary>Töö koguaja jaotus pakkumises (veerg <c>time_breakdown_json</c>, 2.7.16): <see cref="JobTimeBreakdown"/> kompaktne
/// koopia – režiim, kinnitus, lehed, ajad ning masina read ja inimtegevused Jüri järjekorras (võti, silt, ühikud, minutid).
/// JSON-võtmed on snake_case nagu andmebaasi veerud; tundmatud võtmed säilivad lugemisel.</summary>
public sealed class QuoteTimeBreakdown
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [JsonPropertyName("schema")] public string Schema { get; set; } = "finest.quote_time_breakdown";
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    /// <summary><c>weighted</c>, <c>legacy</c> või <c>legacy_facade</c> (human_factor.json laadimata, 2.7.15).</summary>
    [JsonPropertyName("mode")] public string Mode { get; set; } = "";
    [JsonPropertyName("confirmed")] public bool Confirmed { get; set; }
    [JsonPropertyName("sheets")] public double SheetsCount { get; set; }
    [JsonPropertyName("sheets_estimated")] public bool SheetsEstimated { get; set; }
    [JsonPropertyName("sheet_format")] public string SheetFormat { get; set; } = "";
    [JsonPropertyName("machine_min")] public double MachineMin { get; set; }
    [JsonPropertyName("human_min")] public double HumanMin { get; set; }
    [JsonPropertyName("person_min")] public double PersonMin { get; set; }
    [JsonPropertyName("blocking_min")] public double BlockingMin { get; set; }
    [JsonPropertyName("total_min")] public double TotalMin { get; set; }
    [JsonPropertyName("throughput_min")] public double ThroughputMin { get; set; }
    [JsonPropertyName("machine_lines")] public List<QuoteTimeLine> MachineLines { get; set; } = new();
    [JsonPropertyName("human_lines")] public List<QuoteTimeLine> HumanLines { get; set; } = new();
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public static QuoteTimeBreakdown From(JobTimeBreakdown b) => new()
    {
        Mode = b.Mode,
        Confirmed = b.Confirmed,
        SheetsCount = b.SheetsCount,
        SheetsEstimated = b.SheetsEstimated,
        SheetFormat = b.SheetFormatText,
        MachineMin = b.MachineMin,
        HumanMin = b.HumanMin,
        PersonMin = b.PersonMin,
        BlockingMin = b.BlockingMin,
        TotalMin = b.TotalMin,
        ThroughputMin = b.ThroughputMin,
        MachineLines = b.MachineLines.Select(l => new QuoteTimeLine(l.Key, l.Label, l.Units, l.UnitLabel, l.Minutes, l.Note)).ToList(),
        HumanLines = b.HumanActivities.Select(a => new QuoteTimeLine(a.Key, a.Label, a.Units, a.UnitLabel, a.Minutes, a.Note)).ToList(),
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static QuoteTimeBreakdown? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<QuoteTimeBreakdown>(json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Vihje tekst: masina read ja tegevused „silt: N ühikut · M min” kaupa (eesti keeles nagu JobTime).</summary>
    public string Describe()
    {
        static string Num(double v) => v.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
        var lines = new List<string>();
        foreach (var l in MachineLines)
            lines.Add($"{l.Label}: {Num(l.Minutes)} min" + (l.Units > 0 ? $" ({Num(l.Units)} {l.Unit})" : ""));
        foreach (var l in HumanLines)
            lines.Add($"{l.Label}: {Num(l.Minutes)} min" + (l.Units > 0 ? $" ({Num(l.Units)} {l.Unit})" : "") + (string.IsNullOrWhiteSpace(l.Note) ? "" : $" – {l.Note}"));
        lines.Add($"Läbilaskeaeg: {Num(ThroughputMin)} min");
        return string.Join("\n", lines);
    }
}

/// <summary>Üks jaotuse rida: masina rida (<c>cut</c>, <c>sheet_cycle</c>, …) või inimtegevus (<c>sheet_search</c>, …).</summary>
public sealed record QuoteTimeLine(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("units")] double Units,
    [property: JsonPropertyName("unit")] string Unit,
    [property: JsonPropertyName("min")] double Minutes,
    [property: JsonPropertyName("note")] string Note);

public partial class QuoteRepository
{
    private readonly string _dbPath;
    private static readonly JsonSerializerOptions _jo = new() { WriteIndented = false };

    public QuoteRepository(string dbPath) => _dbPath = dbPath;

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();
        return conn;
    }

    // ── Uus pakkumisnumber ────────────────────────────────────────────────

    public string GenerateQuoteNumber()
    {
        var now = DateTime.Now;
        return $"FSC-{now:yyMMdd}-{now:HHmm}";
    }

    // ── Salvesta pakkumine ────────────────────────────────────────────────

    public int Save(QuoteRecord quote)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();

        var rowsJson = JsonSerializer.Serialize(quote.Rows, _jo);

        if (quote.QuoteId <= 0)
        {
            cmd.CommandText = @"
INSERT INTO quotes (quote_number, client_name, machine_id, material_key, status,
                    rows_json, total_eur, total_kg, total_min, notes, updated_at,
                    machine_min, human_min, job_min, time_breakdown_json, cut_time_model)
VALUES ($qn, $cn, $mi, $mk, $st, $rj, $te, $tk, $tm, $no, datetime('now'),
        $mmin, $hmin, $jmin, $tbj, $ctm)
RETURNING quote_id;";
        }
        else
        {
            cmd.CommandText = @"
UPDATE quotes SET client_name=$cn, machine_id=$mi, material_key=$mk, status=$st,
    rows_json=$rj, total_eur=$te, total_kg=$tk, total_min=$tm, notes=$no,
    updated_at=datetime('now'),
    machine_min=$mmin, human_min=$hmin, job_min=$jmin, time_breakdown_json=$tbj, cut_time_model=$ctm
WHERE quote_id=$qid;
SELECT $qid;";
            cmd.Parameters.AddWithValue("$qid", quote.QuoteId);
        }

        cmd.Parameters.AddWithValue("$qn", quote.QuoteNumber);
        cmd.Parameters.AddWithValue("$cn", quote.ClientName ?? "");
        cmd.Parameters.AddWithValue("$mi", quote.MachineId);
        cmd.Parameters.AddWithValue("$mk", quote.MaterialKey);
        cmd.Parameters.AddWithValue("$st", quote.Status);
        cmd.Parameters.AddWithValue("$rj", rowsJson);
        cmd.Parameters.AddWithValue("$te", quote.TotalEur);
        cmd.Parameters.AddWithValue("$tk", quote.TotalKg);
        cmd.Parameters.AddWithValue("$tm", quote.TotalMin);
        cmd.Parameters.AddWithValue("$no", quote.Notes);
        cmd.Parameters.AddWithValue("$mmin", (object?)quote.MachineMin ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$hmin", (object?)quote.HumanMin ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$jmin", (object?)quote.JobMin ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tbj", string.IsNullOrEmpty(quote.TimeBreakdownJson) ? DBNull.Value : quote.TimeBreakdownJson);
        cmd.Parameters.AddWithValue("$ctm", string.IsNullOrEmpty(quote.CutTimeModel) ? DBNull.Value : quote.CutTimeModel);

        var result = cmd.ExecuteScalar();
        if (quote.QuoteId > 0) TouchLink(conn, quote.QuoteId);   // serveriga seotud: muudatus jääb saatmata, kuni see on saadetud
        return result is long id ? (int)id : quote.QuoteId;
    }

    // ── Lae kõik pakkumised ───────────────────────────────────────────────

    public List<QuoteRecord> LoadAll(string? statusFilter = null)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();

        // Serveriga seotud read koos serveri id ja saatmata olekuga: muudatus ja kustutus igas vaates käib seose kaudu.
        if (EnsureLinks(conn, create: false))
        {
            cmd.CommandText = LinkLeftSelect + (statusFilter == null ? "" : " WHERE q.status=$st") + " ORDER BY q.created_at DESC LIMIT 500;";
            if (statusFilter != null) cmd.Parameters.AddWithValue("$st", statusFilter);
            return ReadLinked(cmd);
        }

        cmd.CommandText = statusFilter == null
            ? "SELECT * FROM quotes ORDER BY created_at DESC LIMIT 500;"
            : "SELECT * FROM quotes WHERE status=$st ORDER BY created_at DESC LIMIT 500;";

        if (statusFilter != null)
            cmd.Parameters.AddWithValue("$st", statusFilter);

        using var reader = cmd.ExecuteReader();
        var list = new List<QuoteRecord>();
        // 2.7.16 veerud: puuduvad ainult andmebaasis, mida SqliteBootstrap.EnsureCreated pole veel puutunud – siis null.
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < reader.FieldCount; i++) columns[reader.GetName(i)] = i;
        double? OptionalDouble(string name) => columns.TryGetValue(name, out int i) && !reader.IsDBNull(i) ? reader.GetDouble(i) : null;
        string OptionalString(string name) => columns.TryGetValue(name, out int i) && !reader.IsDBNull(i) ? reader.GetString(i) : "";

        while (reader.Read())
        {
            var q = new QuoteRecord
            {
                QuoteId = reader.GetInt32(reader.GetOrdinal("quote_id")),
                QuoteNumber = reader.GetString(reader.GetOrdinal("quote_number")),
                ClientName = reader.GetString(reader.GetOrdinal("client_name")),
                MachineId = reader.GetString(reader.GetOrdinal("machine_id")),
                MaterialKey = reader.GetString(reader.GetOrdinal("material_key")),
                Status = reader.GetString(reader.GetOrdinal("status")),
                TotalEur = reader.GetDouble(reader.GetOrdinal("total_eur")),
                TotalKg = reader.GetDouble(reader.GetOrdinal("total_kg")),
                TotalMin = reader.GetDouble(reader.GetOrdinal("total_min")),
                Notes = reader.GetString(reader.GetOrdinal("notes")),
                CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
                UpdatedAt = reader.GetString(reader.GetOrdinal("updated_at")),
                MachineMin = OptionalDouble("machine_min"),
                HumanMin = OptionalDouble("human_min"),
                JobMin = OptionalDouble("job_min"),
                TimeBreakdownJson = OptionalString("time_breakdown_json"),
                CutTimeModel = OptionalString("cut_time_model"),
            };

            var rowsJson = reader.GetString(reader.GetOrdinal("rows_json"));
            if (!string.IsNullOrEmpty(rowsJson))
                q.Rows = JsonSerializer.Deserialize<List<QuoteRowRecord>>(rowsJson) ?? new();

            list.Add(q);
        }

        return list;
    }

    // ── Kustuta pakkumine ─────────────────────────────────────────────────

    public void Delete(int quoteId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM quotes WHERE quote_id=$qid;";
        cmd.Parameters.AddWithValue("$qid", quoteId);
        cmd.ExecuteNonQuery();
        RemoveLink(conn, quoteId);
    }

    // ── Uuenda staatus ────────────────────────────────────────────────────

    public void UpdateStatus(int quoteId, string status)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE quotes SET status=$st, updated_at=datetime('now') WHERE quote_id=$qid;";
        cmd.Parameters.AddWithValue("$st", status);
        cmd.Parameters.AddWithValue("$qid", quoteId);
        cmd.ExecuteNonQuery();
        TouchLink(conn, quoteId);
    }
}
