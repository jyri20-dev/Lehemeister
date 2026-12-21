using System.Windows;

// 2.7.16: Ui.Smoke jaotised eraldi failides (tests\Ui.Smoke\*Smoke.cs), et paralleelsed rühmad ei muudaks Program.cs-i.
// Program.cs käivitab kõik ISmokeSection teostused nime järjekorras vahetult enne abifunktsioone:
//     var smokeContext = new SmokeContext(Check, Exercise, t => Make(t, 0), services, configDir);
//     foreach (var smokeSection in SmokeRegistry.All()) Section(smokeSection.Title, () => smokeSection.Run(smokeContext));
// Check = kontroll (PASS/FAIL), Exercise = vaate paigutus ja mallid (dispatcheri vead visatakse), Make = vaate/teenuse loomine
// nagu „every view loads” (väikseima parameetrite arvuga avalik konstruktor), Services = rakenduse teenused,
// ConfigDir = testi väljundi ConfigData (ära kirjuta sinna – kasuta ajutist kausta).

public sealed record SmokeContext(Action<bool, string> Check, Action<FrameworkElement> Exercise, Func<Type, object?> Make,
    IReadOnlyDictionary<Type, object> Services, string ConfigDir);

public interface ISmokeSection { string Title { get; } void Run(SmokeContext ctx); }

static class SmokeRegistry
{
    public static IEnumerable<ISmokeSection> All() => typeof(SmokeRegistry).Assembly.GetTypes()
        .Where(t => typeof(ISmokeSection).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
        .OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => (ISmokeSection)Activator.CreateInstance(t)!);
}
