using FinestSteelCalculator.Core.Models;
namespace FinestSteelCalculator.Core.Services;
public interface IProjectRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task SaveProjectAsync(string name, string kind, LayoutProject project, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> ListProjectsAsync(CancellationToken cancellationToken = default);
}