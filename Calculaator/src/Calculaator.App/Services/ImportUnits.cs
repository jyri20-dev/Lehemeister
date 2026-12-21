using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Kiri v2 (Jüri 08.11): „Laetavad failid” aken (failide nimekiri mõõdu ja kogusega enne importi) on eemaldatud – import algab kohe.
/// Aken pakkus ainult millimeetreid (joonise koordinaat = mm, tolle ei rakendatud), seega kinnitatakse siin sama otsus ilma aknata:
/// fail, mille päis ei ütle mm (tollid, ühikuta), kinnitatakse millimeetritena; ebatavalise mõõdu leid (UNUSUAL_SIZE) jääb
/// impordi kokkuvõttesse ja Import-veergu. Kogus tuleb failist või failinimest (<see cref="ImportPreferences.QuantityFromFileName"/>).
/// </summary>
public static class ImportUnits
{
    /// <summary>Joonise ühik on alati millimeeter (sama mis enne akna „Kinnita” nupul).</summary>
    public const double MillimetreScale = 1.0;

    /// <summary>Kinnitab kõigi kinnitamist vajavate failide ühiku millimeetriks. Tagastab nende failide indeksid, mida tuleb
    /// <see cref="MillimetreScale"/>-iga uuesti lugeda (lugemise mõõtkava erines; tavaliselt tühi loend).</summary>
    public static List<int> ConfirmMillimetres(IReadOnlyList<(string File, DxfParseResult Result)> parsed)
        => parsed.Select((p, i) => (p, i))
            .Where(x => x.p.Result.Units?.NeedsConfirmation == true && !DxfImportService.TryConfirmUnits(x.p.Result, MillimetreScale))
            .Select(x => x.i).ToList();
}
