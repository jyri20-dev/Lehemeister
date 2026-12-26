using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

public interface ISettingsRepository
{
    Task<AppSettings>                  LoadSettingsAsync (CancellationToken ct = default);
    Task<IReadOnlyList<MachineConfig>> LoadMachinesAsync (CancellationToken ct = default);
    Task<IReadOnlyList<MaterialConfig>>LoadMaterialsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TechnologyRule>> LoadTechnologyRulesAsync(CancellationToken ct = default);
    /// <summary>Kalibreerimistabel (cut_time_calibration.json) koos kohaliku BySofti PAR-vahemäluga (<see cref="CutTimeCalibration.Par"/>);
    /// null, kui tabelit pole.</summary>
    Task<CutTimeCalibration?>          LoadCutTimeCalibrationAsync(CancellationToken ct = default);
    /// <summary>Kirjutab kalibreerimistabeli (Seaded: kihtide väärtused, disabled, PAR-mudel): tundmatud võtmed ja kirjete
    /// järjekord jäävad, kirjutus on atomaarne ja vana fail jääb varukoopiaks .backup_&lt;aeg&gt;.</summary>
    Task SaveCutTimeCalibrationAsync(CutTimeCalibration cal, CancellationToken ct = default);
    /// <summary>BySofti PAR-vahemälu (bysoft_par_cache_path või ConfigData\bysoft_par.json); null, kui puudub või on vigane.</summary>
    Task<BySoftParTable?>              LoadBySoftParAsync(CancellationToken ct = default);
    /// <summary>Kirjutab PAR-vahemälu atomaarselt varukoopiaga.</summary>
    Task SaveBySoftParAsync(BySoftParTable table, CancellationToken ct = default);

    Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default);

    /// <summary>Kirjutab machines.json-i uuesti loendist (Masinad leht: muuda, lisa, eemalda, Masinagruppid.xlsx).
    /// Võtmed, mida mudel ei tunne, jäävad alles; <paramref name="backup"/> jätab vana faili machines.json.backup_&lt;aeg&gt; alla.</summary>
    Task SaveMachinesAsync(IReadOnlyList<MachineConfig> machines, bool backup = false, CancellationToken ct = default);

    /// <summary>Uuendab materials.json-is ainult hinnaväljad (price_per_kg, price_per_m2) võtme (Key) järgi.
    /// Kõik muud väljad ja tundmatud materjalid failis jäävad muutmata.</summary>
    Task SaveMaterialPricesAsync(IReadOnlyList<MaterialConfig> materials, CancellationToken ct = default);
    /// <summary>2.7.33: kirjutab antud materjalide tiheduse (võti → g/cm³), muu jääb samaks; tagastab varukoopia tee.</summary>
    Task<string> SaveMaterialDensitiesAsync(IReadOnlyDictionary<string, double> densities, CancellationToken ct = default);

    /// <summary>Eemaldab materials.json-ist need kirjed, mille võti (Key) esineb <paramref name="keys"/>-is.
    /// Tundmatu võti jäetakse vaikimisi vahele.</summary>
    Task DeleteMaterialsAsync(IReadOnlyList<string> keys, CancellationToken ct = default);

    /// <summary>TruTops LTT lõikeparameetrid (ConfigData/cutting_parameters.json); null, kui faili pole või see on vigane.</summary>
    Task<CuttingParameterTable?>       LoadCuttingParametersAsync(CancellationToken ct = default);
    Task SaveCuttingParametersAsync(CuttingParameterTable table, CancellationToken ct = default);
    /// <summary>TruTopsi reeglistikud (ConfigData/trutops_rules.json, valikuline); null, kui faili pole või see on vigane.</summary>
    Task<TruTopsRules?>                LoadTruTopsRulesAsync(CancellationToken ct = default);

    /// <summary>Kliendid (clients.json) — kellele kalkulatsioone/Monitor-eksporte tehakse.</summary>
    Task<IReadOnlyList<ClientConfig>>  LoadClientsAsync(CancellationToken ct = default);
    /// <summary>Kirjutab terve kliendinimekirja üle (lisamine/kustutamine/ümbernimetamine kõik siit).</summary>
    Task SaveClientsAsync(IReadOnlyList<ClientConfig> clients, CancellationToken ct = default);
}
