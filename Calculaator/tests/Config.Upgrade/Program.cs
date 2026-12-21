using System.Globalization;
using System.Text;

// 2.7.16 konfiguratsiooni uuendus (D8, spetsifikatsioon ptk 4.4) ja JSON-taseme lõikeaja profiil (ptk 1.6):
// 2.7.15 kasutaja ConfigData (c5c875e fikstuur + käsitsi muudatused) + sünteetiline 2.7.16 ConfigDefaults ajutises kaustas.
// Kasutaja profiili (%LOCALAPPDATA%) ei kirjutata: varukoopiate kaust ja upgrade_state.json on ajutises kaustas.
// dotnet run -c Release --project tests\Config.Upgrade

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE"); // komakohaga keel: JSON peab olema keelest sõltumatu
int passed = 0, failed = 0;
void Check(bool condition, string name)
{
    Console.WriteLine((condition ? "PASS: " : "FAIL: ") + name);
    if (condition) passed++; else failed++;
}
void Group(string title, Action body)
{
    try { body(); }
    catch (Exception ex) { Check(false, $"{title}: erind {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
}

string root = Path.Combine(Path.GetTempPath(), "config-upgrade-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Group("ConfigUpgrade", () => UpgradeTests.Run(Check, Path.Combine(root, "upgrade")));
    Group("CutTimeProfiles", () => ProfileTests.Run(Check, Path.Combine(root, "profiles")));
    // 2.7.17: 2.7.16 paigaldus saab 11 jõudluse võtit (perf_*) ja config_version 2.7.17.
    Group("ConfigUpgrade 2.7.17", () => Upgrade2717Tests.Run(Check, Path.Combine(root, "upgrade2717")));

    // 2.7.28: twinline_beam_mm (TwinLine kiire laius) ja config_version 2.7.28.
    Group("ConfigUpgrade 2.7.28", () => Upgrade2728Tests.Run(Check, Path.Combine(root, "upgrade2728")));
    Group("ConfigUpgrade 2.7.28 kontroll", () => Upgrade2728KontrollTests.Run(Check, Path.Combine(root, "upgrade2728k")));
    // 2.7.29: masina twinline (machines.json) ja config_version 2.7.29.
    Group("ConfigUpgrade 2.7.29", () => Upgrade2729Tests.Run(Check, Path.Combine(root, "upgrade2729")));

    // ── Integraatori eeltöö (spetsifikatsioon ptk 7.4 p 6): JSON CutTimeProfiles vs Core CutTimeProfile ─────────────
    Group("ProfileEquivalence", () => ProfileEquivalenceTests.Run(Check, Path.Combine(root, "equivalence")));
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { /* ajutine kaust jääb */ }
}

Console.WriteLine($"Config.Upgrade: {passed} checks passed, {failed} failed.");
return failed == 0 ? 0 : 1;
