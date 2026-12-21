using FinestSteelCalculator.Core.Models;
namespace FinestSteelCalculator.Core.Services;
public interface ILayoutPersistenceService
{
    Task SaveAsync(string path, LayoutProject project, CancellationToken cancellationToken = default);
    Task<LayoutProject> LoadAsync(string path, CancellationToken cancellationToken = default);
}