using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

int passed = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
    Console.WriteLine("PASS: " + message); passed++;
}

var film = new MaterialConfig { Mark = "AW5754 H22 kilega", Name = "3 AW5754 H22 kilega" };
Check(MaterialSelection.Grade("AW5754H22") == "AW5754 H22", "Compact alloy and temper name");
Check(MaterialSelection.Grade("AW5754 H111 2x4m leht") == "AW5754 H111", "Sheet dimensions do not create another grade");
Check(MaterialSelection.Matches(film, "AW5754 H22", true) && !MaterialSelection.Matches(film, "AW5754 H22", false), "Film is an independent stock filter");
Check(MaterialSelection.Grade("AW5754 H114 rihvel") != MaterialSelection.Grade("AW5754 H111"), "Distinct tempers and ribbed sheet are preserved");
Check(CutGasRecommendation.For(new MaterialConfig { Group = "must_teras" }) == "O2"
      && CutGasRecommendation.For(new MaterialConfig { Group = "alumiinium" }) == "N2"
      && CutGasRecommendation.For(new MaterialConfig { Group = "roostevaba" }) == "N2", "Sales gas defaults");

var fiber = new MachineConfig { Id = "fiiber", BedWidthMm = 3106, BedHeightMm = 1582 };
Check(MachineSheetPolicy.Fits(fiber, 3000, 1500) && MachineSheetPolicy.Fits(fiber, 1500, 3000), "Nominal fiber sheet fits in either orientation");
Check(!MachineSheetPolicy.Fits(fiber, 6000, 2000) && !MachineSheetPolicy.Fits(fiber, 3100, 1500), "Imported larger bed does not override fiber limit");
Check(MachineSheetPolicy.Fits(new MachineConfig { Id = "gaas" }, 6000, 2500)
      && !MachineSheetPolicy.Fits(new MachineConfig { Id = "gaas" }, 6001, 2500), "Confirmed gas table maximum");

const long gb = 1024L * 1024 * 1024;
Check(PerformanceSettings.AutoMemoryFloorBytes(128 * gb) == 4 * gb
      && PerformanceSettings.AutoMemoryFloorBytes(8 * gb) == 4 * gb
      && PerformanceSettings.AutoMemoryFloorBytes(4 * gb) == gb, "Automatic memory minimum");
Check(PerformanceSettings.NestMemoryLimitBytes(new AppSettings { PerfNestMemoryMode = "mb", PerfNestMemoryMb = 65536 }, 128 * gb, 100 * gb) == 64 * gb, "64 GB custom memory budget");

Part part = new() { Id = "A", WidthMm = 20, HeightMm = 10, Quantity = 6,
    Outlines = new() { new() { new(0, 0), new(20, 0), new(20, 10), new(0, 10) } } };
NestSheet Sheet(int repeat, double x = 5, double width = 100) => new()
{
    Width = width, Height = 50, RepeatCount = repeat,
    PlacedParts = new() { new PlacedPart { Part = part, X = x, Y = 5, Width = 20, Height = 10 } }
};
var original = new[] { Sheet(3), Sheet(2) };
var input = LayoutRebuild.Parts(original);
Check(input.Count == 1 && input[0].Quantity == 5 && part.Quantity == 6
      && !ReferenceEquals(input[0].Outlines, part.Outlines), "Repeat counts are summed and original geometry is not mutated");
var rules = new NestRules(2, 2);
Check(LayoutRebuild.CanReplace(original, new[] { Sheet(5) }, rules), "Quantity-preserving valid result is accepted");
Check(!LayoutRebuild.CanReplace(original, new[] { Sheet(4) }, rules), "Missing copies reject the result");
Check(!LayoutRebuild.CanReplace(original, new[] { Sheet(6) }, rules), "Extra copies reject the result");
Check(!LayoutRebuild.CanReplace(original, new[] { Sheet(5, x: 99) }, rules), "Outside-sheet geometry rejects the result");
Check(!LayoutRebuild.CanReplace(original, new[] { Sheet(5, width: 200) }, rules), "Higher material use rejects the result");
var window=LayoutRebuild.SparseWindow(original,3);
Check(window.Selected.Sum(s=>s.ProducedPartCount)==3 && window.Retained.Sum(s=>s.ProducedPartCount)==2
      && original[0].RepeatCount==3 && original[1].RepeatCount==2,"Sparse window splits repeated physical sheets without mutating the accepted layout");
Check(LayoutRebuild.MatchesInput(original,input),"Same production input can retain incumbent");
input[0].WidthMm+=1;Check(!LayoutRebuild.MatchesInput(original,input),"Changed geometry cannot retain an unrelated incumbent");
Check(!LayoutRebuild.CanReplace(new[]{Sheet(5)},new[]{Sheet(5,x:30)},rules),"Same stock and quantities but a shorter reusable strip reject degradation");
var fiveWindow=LayoutRebuild.SparseWindow(original,5);
Check(fiveWindow.Selected.Sum(s=>s.ProducedPartCount)==5 && fiveWindow.Retained.Count==0
      && original.Sum(s=>s.ProducedPartCount)==5,"Five-sheet optimisation window retains complete quantities without changing repeated sheets");
Console.WriteLine($"{passed} checks passed.");
