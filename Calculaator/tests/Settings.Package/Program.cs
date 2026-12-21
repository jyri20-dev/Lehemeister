using System.Globalization;
using System.Text;

// 2.7.16 seadete pakett (D6, spetsifikatsioon ptk 4.3): eksport → import edasi-tagasi, saladused, vigane pakett, osaline
// import, süstitud viga (kõik taastatud), ConfigDiff, logo, tehnoloogiatabelite linnuke, kaustaimport 2.7.15 fikstuurist
// (c5c875e repo failid) koos konfiguratsiooni uuendusega, varukoopiate taastamine. Kõik ajutises kaustas (kasutaja profiili
// ei kirjutata). Proprietaarseid tabeleid ei kasutata – cutting_parameters.json on sünteetiline.
// dotnet run -c Release --project tests\Settings.Package

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");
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

string root = Path.Combine(Path.GetTempPath(), "settings-package-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Group("SettingsPackage", () => PackageTests.Run(Check, root));
    Group("SettingsPackage time additions", () => TimeAdjustmentPackageTests.Run(Check, Path.Combine(root, "time-additions")));
    // 2.7.17: jõudluse võtmed (perf_*) paketis ja 2.7.16 paketi import 2.7.17-sse.
    Group("SettingsPackage 2.7.17", () => Perf2717PackageTests.Run(Check, Path.Combine(root, "perf2717")));
    // 2.7.28: TwinLine kiire laius (twinline_beam_mm) paketis ja 2.7.17 paketi import 2.7.28-sse.
    Group("SettingsPackage 2.7.28", () => TwinLinePackageTests.Run(Check, Path.Combine(root, "twinline2728")));
    Group("SettingsPackage 2.7.28 kontroll", () => TwinLinePackageKontrollTests.Run(Check, Path.Combine(root, "twinline2728k")));
    // 2.7.29: masina twinline (machines.json) paketis ja 2.7.28 paketi import 2.7.29-sse.
    Group("SettingsPackage 2.7.29", () => TwinLinePackage2729Tests.Run(Check, Path.Combine(root, "twinline2729")));
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { /* ajutine kaust jääb */ }
}

Console.WriteLine($"Settings.Package: {passed} checks passed, {failed} failed.");
return failed == 0 ? 0 : 1;
