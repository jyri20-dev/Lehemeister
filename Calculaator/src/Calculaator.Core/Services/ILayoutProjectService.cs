using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

public interface ILayoutProjectService
{
    Task<long> SaveProjectAsync(LayoutProject project, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LayoutProject>> ListProjectsAsync(string kind = "layout", CancellationToken cancellationToken = default);
}
