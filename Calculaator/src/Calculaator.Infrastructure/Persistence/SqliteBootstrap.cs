using Microsoft.Data.Sqlite;

namespace FinestSteelCalculator.Infrastructure.Persistence;

public static class SqliteBootstrap
{
    /// <summary>2.7.16 (w2-total-ui, spetsifikatsioon ptk 3 „Pakkumiste ajalugu”): töö koguaja veerud tabelis <c>quotes</c>.
    /// <c>total_min</c> jääb lõikeajaks (ühilduvus); <c>machine_min</c> = masinaaeg, <c>human_min</c> = inimfaktor,
    /// <c>job_min</c> = koguaeg, <c>time_breakdown_json</c> = jaotus (masina read ja tegevused), <c>cut_time_model</c> = valitud masina
    /// lõikeaja profiil („2.7.15” / „2.7.16”). Vanas andmebaasis lisatakse veerg ainult siis, kui <c>PRAGMA table_info(quotes)</c> seda
    /// ei näita; vanad read jäävad loetavaks (uued veerud NULL).</summary>
    public static readonly IReadOnlyList<(string Name, string Type)> QuoteTimeColumns = new[]
    {
        ("machine_min", "REAL"),
        ("human_min", "REAL"),
        ("job_min", "REAL"),
        ("time_breakdown_json", "TEXT"),
        ("cut_time_model", "TEXT"),
    };

    public static void EnsureCreated(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
PRAGMA journal_mode=WAL;

CREATE TABLE IF NOT EXISTS settings (
    key        TEXT PRIMARY KEY,
    value_json TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS machines (
    machine_id TEXT PRIMARY KEY,
    data_json  TEXT NOT NULL,
    visible    INTEGER NOT NULL DEFAULT 1,
    sort_order INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS materials (
    material_key TEXT PRIMARY KEY,
    data_json    TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS projects (
    project_id  INTEGER PRIMARY KEY AUTOINCREMENT,
    name        TEXT NOT NULL UNIQUE,
    kind        TEXT NOT NULL DEFAULT 'layout',
    payload_json TEXT NOT NULL,
    created_at  TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at  TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE IF NOT EXISTS autosaves (
    autosave_key TEXT PRIMARY KEY,
    payload_json TEXT NOT NULL,
    updated_at   TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

-- Pakkumiste / kalkulatsioonide ajalugu (2.7.16: töö koguaja veerud machine_min … cut_time_model, vt QuoteTimeColumns)
CREATE TABLE IF NOT EXISTS quotes (
    quote_id     INTEGER PRIMARY KEY AUTOINCREMENT,
    quote_number TEXT NOT NULL,
    client_name  TEXT NOT NULL DEFAULT '',
    machine_id   TEXT NOT NULL DEFAULT '',
    material_key TEXT NOT NULL DEFAULT '',
    status       TEXT NOT NULL DEFAULT 'draft',
    rows_json    TEXT NOT NULL DEFAULT '[]',
    total_eur    REAL NOT NULL DEFAULT 0.0,
    total_kg     REAL NOT NULL DEFAULT 0.0,
    total_min    REAL NOT NULL DEFAULT 0.0,
    notes        TEXT NOT NULL DEFAULT '',
    created_at   TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at   TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
    machine_min  REAL,
    human_min    REAL,
    job_min      REAL,
    time_breakdown_json TEXT,
    cut_time_model TEXT
);

CREATE INDEX IF NOT EXISTS idx_quotes_created ON quotes(created_at DESC);
CREATE INDEX IF NOT EXISTS idx_quotes_status  ON quotes(status);

-- Kalkulatsiooni audit logi
CREATE TABLE IF NOT EXISTS calc_audit (
    audit_id     INTEGER PRIMARY KEY AUTOINCREMENT,
    calc_id      TEXT NOT NULL,
    input_hash   TEXT NOT NULL,
    part_name    TEXT NOT NULL,
    machine_id   TEXT NOT NULL,
    result_json  TEXT NOT NULL,
    created_at   TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE INDEX IF NOT EXISTS idx_audit_hash ON calc_audit(input_hash);
";
        cmd.ExecuteNonQuery();
        AddMissingQuoteColumns(conn);
    }

    /// <summary>Tabeli <c>quotes</c> veerunimed (<c>PRAGMA table_info</c>) deklareerimise järjekorras.</summary>
    public static IReadOnlyList<string> QuoteColumns(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA table_info(quotes);";
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        int nameOrdinal = reader.GetOrdinal("name");
        while (reader.Read()) names.Add(reader.GetString(nameOrdinal));
        return names;
    }

    /// <summary>Vana (2.7.15) andmebaas: lisab <see cref="QuoteTimeColumns"/> veerud, mida <c>PRAGMA table_info(quotes)</c> ei näita.
    /// Olemasolevat veergu ei puututa, teine käivitus ei muuda skeemi.</summary>
    private static void AddMissingQuoteColumns(SqliteConnection conn)
    {
        var existing = new HashSet<string>(QuoteColumns(conn), StringComparer.OrdinalIgnoreCase);
        foreach (var (name, type) in QuoteTimeColumns)
        {
            if (existing.Contains(name)) continue;
            using var alter = conn.CreateCommand();
            alter.CommandText = $"ALTER TABLE quotes ADD COLUMN {name} {type};";
            alter.ExecuteNonQuery();
        }
    }
}
