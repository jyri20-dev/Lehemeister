using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Serialization;
namespace FinestSteelCalculator.Infrastructure.Services;
public class JsonLayoutPersistenceService : ILayoutPersistenceService
{
    private readonly JsonSerializerOptions _options = JsonOptionsFactory.CreateIndented();
    public async Task SaveAsync(string path, LayoutProject project, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(project, _options), cancellationToken);
    }
    public async Task<LayoutProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(path, cancellationToken);
        return JsonSerializer.Deserialize<LayoutProject>(json, _options) ?? new LayoutProject();
    }
}