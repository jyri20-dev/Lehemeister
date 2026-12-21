using System.Text.Json;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Serialization;
namespace FinestSteelCalculator.Infrastructure.Services;
public class JsonSettingsService : ISettingsService
{
    private readonly string _settingsPath;
    private readonly JsonSerializerOptions _options = JsonOptionsFactory.CreateIndented();
    public JsonSettingsService(string settingsPath) { _settingsPath = settingsPath; }
    public async Task<Dictionary<string, object?>> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_settingsPath)) return new Dictionary<string, object?>();
        await using var stream = File.OpenRead(_settingsPath);
        var raw = await JsonSerializer.DeserializeAsync<Dictionary<string, object?>>(stream, _options, cancellationToken);
        return raw ?? new Dictionary<string, object?>();
    }
    public async Task SaveAsync(Dictionary<string, object?> settings, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        await File.WriteAllTextAsync(_settingsPath, JsonSerializer.Serialize(settings, _options), cancellationToken);
    }
}