using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

public interface INestingService
{
    Task<IReadOnlyList<NestSheet>> BuildNestAsync(
        IEnumerable<Part> parts,
        double sheetWidth,
        double sheetHeight,
        double gap,
        double margin,
        CancellationToken cancellationToken = default,
        int rotationStepDeg = 90,
        bool trueShape = true,
        bool useHoles = false);

    Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(
        IEnumerable<Part> parts,
        IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
        double gap,
        double margin,
        CancellationToken cancellationToken = default,
        int rotationStepDeg = 90,
        bool trueShape = true,
        bool useHoles = false);
}
