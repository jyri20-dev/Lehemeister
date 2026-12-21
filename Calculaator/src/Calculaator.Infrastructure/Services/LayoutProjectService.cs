using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using Microsoft.Data.Sqlite;

namespace FinestSteelCalculator.Infrastructure.Services;

public class LayoutProjectService : ILayoutProjectService
{
    private readonly string _dbPath;

    public LayoutProjectService(string dbPath)
    {
        _dbPath = dbPath;
    }

    public async Task<long> SaveProjectAsync(LayoutProject project, CancellationToken cancellationToken = default)
    {
        using var con = new SqliteConnection($"Data Source={_dbPath}");
        await con.OpenAsync(cancellationToken);
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
INSERT INTO projects(name, kind, payload_json) VALUES($name, $kind, $payload)
ON CONFLICT(name) DO UPDATE SET payload_json=excluded.payload_json, updated_at=CURRENT_TIMESTAMP;
SELECT project_id FROM projects WHERE name=$name;";
        cmd.Parameters.AddWithValue("$name", project.Name);
        cmd.Parameters.AddWithValue("$kind", project.Kind);
        cmd.Parameters.AddWithValue("$payload", project.PayloadJson);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result);
    }

    public async Task<IReadOnlyList<LayoutProject>> ListProjectsAsync(string kind = "layout", CancellationToken cancellationToken = default)
    {
        using var con = new SqliteConnection($"Data Source={_dbPath}");
        await con.OpenAsync(cancellationToken);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT project_id, name, kind, payload_json, created_at, updated_at FROM projects WHERE kind=$kind ORDER BY updated_at DESC";
        cmd.Parameters.AddWithValue("$kind", kind);
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var list = new List<LayoutProject>();
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new LayoutProject
            {
                ProjectId = reader.GetInt64(0),
                Name = reader.GetString(1),
                Kind = reader.GetString(2),
                PayloadJson = reader.GetString(3),
                CreatedAt = DateTime.TryParse(reader.GetString(4), out var ca) ? ca : DateTime.UtcNow,
                UpdatedAt = DateTime.TryParse(reader.GetString(5), out var ua) ? ua : DateTime.UtcNow
            });
        }
        return list;
    }
}
