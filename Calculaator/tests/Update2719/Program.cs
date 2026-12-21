using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
void Check(bool condition, string message) { if (!condition) throw new Exception(message); Console.WriteLine("PASS: " + message); }
using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "materials.json")));
var materials = json.RootElement.EnumerateObject().Select(entry => new MaterialConfig {
    Key = entry.Name, Mark = entry.Value.GetProperty("mark").GetString() ?? "",
    Name = entry.Value.GetProperty("name").GetString() ?? "",
    ThicknessMm = entry.Value.GetProperty("thickness_mm").GetDouble()
}).ToList();
var full = materials.Where(m => MaterialSelection.Matches(m, "AW5754", false)).Select(m => m.ThicknessMm).Distinct().OrderBy(t => t).ToArray();
Check(full.SequenceEqual(new double[] { 0.5, 1, 1.2, 1.25, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10, 12, 15, 20, 25, 30, 40, 45, 50 }), "AW5754 full real catalog thickness range");
Check(materials.Where(m => m.Mark.Contains("5754")).Select(m => MaterialSelection.Alloy(m.Mark)).Distinct().Count() == 2, "AW5754: ordinary and ribbed products, no dimension duplicates");
Check(materials.Any(m => MaterialSelection.Matches(m, "AW5754", false, temper: "H111") && m.ThicknessMm == 50), "H111 precise filter preserves 50 mm stock");
Check(materials.Where(m => MaterialSelection.Matches(m, "AW5754", true)).Select(m => m.ThicknessMm).OrderBy(t => t).SequenceEqual(new double[] { 4, 5 }), "Film filter returns only recorded 4 and 5 mm stock");
Check(MaterialSelection.IsAnodized(new MaterialConfig { Mark = "AW5005 anod+kile" }), "Abbreviated anodized finish");
Check(!MaterialSelection.IsAnodized(new MaterialConfig { Mark = "AW5005AQ kiletatud, pole anodeeritud" }), "Not anodized is excluded from anodized stock");
Check(materials.Where(m => MaterialSelection.Matches(m, "AW5005", true, true)).Select(m => m.ThicknessMm).OrderBy(t => t).SequenceEqual(new double[] { 1, 1.5, 2, 3 }), "Anodized and film filters work independently on real stock");
Check(new MachineConfig { Name = "Fiiber" }.ToString() == "Fiiber", "Selected machine renders its name");
var input = new FinalCheckInput { SelectedMaterialKey = "stock", SelectedMaterialFound = true, SelectedThicknessMm = 3, Require = new[] { "material", "thickness" } };
var issues = FinalCheck.Evaluate(input);
Check(issues.Any(i => i.Code == "REQ" && i.Level == FinalCheckLevel.Error), "No machine cannot pass even when config omits machine requirement");
Check(!FinalCheckPolicy.CanConfirm(issues, Array.Empty<string>()), "Acknowledging warnings cannot bypass missing machine");
input.MachineId = "fiber";
Check(!FinalCheck.Evaluate(input).Any(i => i.Code == "REQ"), "Selecting a machine clears the required selection error");
Check(MaterialSelection.MatchesDisplay(new MaterialConfig { Mark = "AW5754 H22 kilega" }, "AW5754 anodeeritud"), "Film stock belongs to the requested anodized display option");
Check(!MaterialSelection.MatchesDisplay(new MaterialConfig { Mark = "AW5754 H22 kilega" }, "AW5754"), "Plain display option excludes coated stock");
Check(MaterialSelection.MatchesDisplay(new MaterialConfig { Mark = "AW5005 anod+kile" }, "AW5005 anodeeritud"), "Anodized stock belongs to the same display option");
input.MachineBedWidthMm = 3000; input.MachineBedHeightMm = 1500;
input.MaxSheetWidthMm = 3000; input.MaxSheetHeightMm = 1500;
input.SelectedSheetFitCalculated = true; input.SelectedSheetFormats = "3000 × 1500 mm";
input.Rows = new[] { new FinalCheckRow { RowId = "part", Name = "MF01016915", WidthMm = 2620, HeightMm = 350, Quantity = 1, ThicknessMm = 3 } };
Check(!FinalCheck.Evaluate(input).Any(i => i.Code == "H16"), "2620x350 part fits selected 3000x1500 sheet");
input.MaxSheetWidthMm = 1500; input.MaxSheetHeightMm = 1000;
Check(!FinalCheck.Evaluate(input).Any(i => i.Code == "H16"), "Actual fit across selected sheets takes precedence over a single summary size");
input.Rows[0].DoesNotFitSheet = true;
Check(FinalCheck.Evaluate(input).Any(i => i.Code == "H16"), "Non-fitting selected sheet still raises a warning");
Console.WriteLine("All 2.7.19–2.7.21 checks passed.");
