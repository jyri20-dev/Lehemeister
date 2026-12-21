using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf;

/// <summary>
/// Kerge DI asendus — registreerib teenused üks kord App käivitamisel.
/// See on vaheseis SharedState static-ult Microsoft.Extensions.DI peale minemiseks.
///
/// Kasutamine:
///   // App.xaml.cs OnStartup-s:
///   ServiceLocator.Register();
///
///   // Kõikjal koodis:
///   var nest = ServiceLocator.Get&lt;INestingService&gt;();
///
/// Tulevikus: asenda Microsoft.Extensions.DependencyInjection Host-iga.
/// </summary>
public static class ServiceLocator
{
    private static readonly Dictionary<Type, object> _services = new();

    // ─── Registreerimine ─────────────────────────────────────────────────

    public static void Register(string configDir, string dbPath)
    {
        // Infrastruktuuri teenused
        var settingsRepo = new SettingsRepository(configDir);
        // PackingSolver (engines/packingsolver); falls back to the legacy heuristic if the exe is missing.
        var nestingService = new PackingSolverNestingService(new NestingService());
        var dxfService = new DxfImportService();
        var pricingService = new object(); // PricingService on static, ei vaja registreerimist

        Add<IDxfImportService>(dxfService);
        Add<INestingService>(nestingService);
        Add<SettingsRepository>(settingsRepo);
    }

    private static void Add<T>(object instance) where T : class
        => _services[typeof(T)] = instance;

    // ─── Lahendamine ─────────────────────────────────────────────────────

    public static T Get<T>() where T : class
    {
        if (_services.TryGetValue(typeof(T), out var svc) && svc is T typed)
            return typed;
        throw new InvalidOperationException(
            $"Teenus {typeof(T).Name} ei ole registreeritud. " +
            $"Kutsu ServiceLocator.Register() App.xaml.cs OnStartup-s.");
    }

    public static bool TryGet<T>(out T? service) where T : class
    {
        if (_services.TryGetValue(typeof(T), out var svc) && svc is T typed)
        {
            service = typed;
            return true;
        }
        service = null;
        return false;
    }
}
