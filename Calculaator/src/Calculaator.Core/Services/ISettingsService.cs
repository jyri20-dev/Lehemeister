namespace FinestSteelCalculator.Core.Services;
public interface ISettingsService
{
    Task<Dictionary<string, object?>> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(Dictionary<string, object?> settings, CancellationToken cancellationToken = default);
}