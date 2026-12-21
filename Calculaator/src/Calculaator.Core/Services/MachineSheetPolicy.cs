using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>Confirmed physical machine limits; independent of imported configuration.</summary>
public static class MachineSheetPolicy
{
    public static bool IsFiber(MachineConfig machine)
        => (machine.Id + " " + machine.Name + " " + machine.MonitorCode).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(s => s.StartsWith("fiiber", StringComparison.OrdinalIgnoreCase) || s.StartsWith("fiber", StringComparison.OrdinalIgnoreCase));

    public static (double Width, double Height) Bed(MachineConfig machine)
    {
        if (IsFiber(machine)) return (Math.Min(3000, Math.Max(machine.BedWidthMm, machine.BedHeightMm)), Math.Min(1500, Math.Min(machine.BedWidthMm, machine.BedHeightMm)));
        if (machine.Id.Equals("gaas", StringComparison.OrdinalIgnoreCase) || machine.MonitorCodeOrDefault == "GAAS") return (6000, 2500);
        return (machine.BedWidthMm, machine.BedHeightMm);
    }

    public static bool Fits(MachineConfig machine, double width, double height)
    {
        var bed = Bed(machine);
        return double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0
            && ((width <= bed.Width + 0.001 && height <= bed.Height + 0.001)
                || (height <= bed.Width + 0.001 && width <= bed.Height + 0.001));
    }
}
