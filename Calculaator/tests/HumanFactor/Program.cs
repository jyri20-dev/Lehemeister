// Inimfaktor, töö koguaeg ja human_factor.json (2.7.16 spetsifikatsioon ptk 1.5, 2, 3):
//   dotnet run -c Release --project tests\HumanFactor
// ModelTests.cs: vaikeväärtused ja skeem (a), T1–T10 (b–i4), cfg == null → 2.7.15 (m), lisajuhud (tingimused, hinnang, jaotus).
// RepositoryTests.cs: migratsioon (j), vigane fail (k), SyncLegacyToMachines (l), kontrolli reeglid, salvestus/eksport/import.
using System.Globalization;
using System.Text;

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", Path.Combine(Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
Console.OutputEncoding = Encoding.UTF8;
// Komaga lokaat: JSON ja arvutus ei tohi sellest sõltuda.
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("et-EE");

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

ModelTests.Run(Check);
DensityWarningTests.Run(Check);
await RepositoryTests.RunAsync(Check);

Console.WriteLine($"HumanFactor: {passed} checks passed.");
