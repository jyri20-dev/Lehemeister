namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>File locations of the standalone or Lehemeister-hosted workspace.</summary>
public static class WorkspacePaths
{
    public static string Assets { get; set; } = AppContext.BaseDirectory;
    public static string Config { get; set; } = Path.Combine(AppContext.BaseDirectory, "ConfigData");
    public static string ImportRuntime { get; set; } = Path.Combine(AppContext.BaseDirectory, "import-runtime");
}
