using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// Sorteerija S0 (Jüri 21.10.2026 vastused 5, 7, 11, 21): igal kalkulatsiooni real on oma paksus. Sildi / korrastaja kausta / operaatori paksus
/// on detaili oma – paksuse üldvalik ega margi või materjali vahetus seda üle ei kirjuta; paksuseta rida jääb 0 (punane), kuni operaator valib, ja
/// blokeerib nestingu ja ekspordi. DXF korrastaja väljundkausta lugeja (paksuse kaustad, „Paksuseta”, _NTK, _joonisN, 12 märki) ja kausta import
/// lehe kaudu. Ainult sünteetilised failid ajutises kaustas.
/// </summary>
sealed class SorterS0Smoke : ISmokeSection
{
    public string Title => "sorter S0: own row thickness and the DXF sorter output folder";

    const string NoThickness = "— paksus —";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), "s0-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            Reader(check, dir);
            Page(ctx, dir);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── 1. The folder reader (pure) ─────────────────────────────────────────────────────────────────────────────────────
    static void Reader(Action<bool, string> check, string dir)
    {
        check(SorterOutputFolder.ThicknessOfFolder("5mm") == 5 && SorterOutputFolder.ThicknessOfFolder("5.5mm") == 5.5 && SorterOutputFolder.ThicknessOfFolder("5,5 MM") == 5.5
              && SorterOutputFolder.ThicknessOfFolder("Paksuseta") == null && SorterOutputFolder.ThicknessOfFolder("0mm") == null && SorterOutputFolder.ThicknessOfFolder("5 mm x") == null,
            "thickness folders: 5mm, 5.5mm, '5,5 MM' are thicknesses; Paksuseta, 0mm and other names are not");
        check(SorterOutputFolder.ParseFileName("A1_2TK.dxf") == ("A1", 2) && SorterOutputFolder.ParseFileName("A1_2TK_joonis3.dxf") == ("A1", 2)
              && SorterOutputFolder.ParseFileName("B_7tk.DXF") == ("B", 7) && SorterOutputFolder.ParseFileName("C.dxf") == ("C", null)
              && SorterOutputFolder.ParseFileName("D_0TK.dxf") == ("D_0TK", null) && SorterOutputFolder.ParseFileName("02-21_1TK.dxf") == ("02-21", 1),
            "file names: _NTK is the quantity, _joonisN is dropped, a name without _NTK has no quantity (not silently 1), _0TK is part of the name");
        check(SorterOutputFolder.ParseFileName("0756 3 pce.dxf") == ("0756", 3) && SorterOutputFolder.ParseFileName("0838+B-4pcs.dxf") == ("0838+B", 4)
              && SorterOutputFolder.ParseFileName("E_5 PC.dxf") == ("E", 5) && SorterOutputFolder.ParseFileName("F (6tk).dxf") == ("F", 6)
              && SorterOutputFolder.ParseFileName("A2TK.dxf") == ("A2TK", null) && SorterOutputFolder.ParseFileName("PLAAT_10.dxf") == ("PLAAT_10", null),
            "file names: the quantity may also be written _N tk, N pce, -Npcs, _N PC or (Ntk); a separator is required (A2TK stays a name)");

        string output = Path.Combine(dir, "korrastaja");
        void Touch(string relative) { string path = Path.Combine(output, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "0\nEOF\n"); }
        Touch(@"5mm\A1_2TK.dxf"); Touch(@"5mm\A1_2TK_joonis2.dxf"); Touch(@"5mm\loe.txt"); Touch(@"5.5mm\B2.dxf");
        Touch(@"Paksuseta\C3_4TK.dxf"); Touch(@"Paksuseta\ABCDEFGHIJKLM_1TK.dxf"); Touch(@"lahtine.dxf"); Touch(@"muu\D4_1TK.dxf"); Touch(@"5mm\sygav\E5_1TK.dxf");
        var entries = SorterOutputFolder.Read(output);
        string Codes(SorterOutputEntry e) => string.Join("+", e.Notes.Select(n => n.Code));
        check(entries.Count == 7, $"the output folder gives 7 DXF rows (no .txt, nothing deeper than one level): {entries.Count}");
        if (entries.Count != 7) return;
        check(entries[0].Name == "A1" && entries[0].Quantity == 2 && entries[0].ThicknessMm == 5 && entries[0].Notes.Count == 0
              && entries[1].Name == "A1" && entries[1].ThicknessMm == 5 && entries[2].Name == "B2" && entries[2].ThicknessMm == 5.5 && entries[2].Quantity == null && Codes(entries[2]) == "SORTER_NO_QUANTITY",
            $"thickness rows first, by thickness: {string.Join(", ", entries.Select(e => $"{e.Name}/{e.ThicknessMm?.ToString() ?? "-"}/{e.Quantity?.ToString() ?? "-"}/{Codes(e)}"))}");
        var noThickness = entries.Skip(3).ToList();
        check(noThickness.All(e => e.ThicknessMm == null)
              && noThickness.Any(e => e.Name == "C3" && e.Quantity == 4 && Codes(e) == "SORTER_NO_THICKNESS")
              && noThickness.Any(e => e.Name == "ABCDEFGHIJKLM" && Codes(e) == "SORTER_NO_THICKNESS+SORTER_NAME_LENGTH" && e.Notes.Any(n => n.Severity == ImportSeverity.Warning && n.MessageEn != null))
              && noThickness.Any(e => e.Name == "lahtine" && Codes(e) == "SORTER_FOLDER+SORTER_NO_QUANTITY")
              && noThickness.Any(e => e.Name == "D4" && Codes(e) == "SORTER_FOLDER" && e.Notes[0].Message.Contains("'muu'")),
            "Paksuseta, loose and unknown-folder files have no thickness (nothing is chosen); a 13-character name is kept whole with a warning (12 allowed)");
        var one = SorterOutputFolder.Read(Path.Combine(output, "5mm"));
        check(one.Count == 2 && one.All(e => e.ThicknessMm == 5 && e.Notes.Count == 0) && SorterOutputFolder.LooksLikeOutput(output)
              && SorterOutputFolder.LooksLikeOutput(Path.Combine(output, "Paksuseta")) && !SorterOutputFolder.LooksLikeOutput(Path.Combine(output, "muu")),
            "a thickness folder picked by itself gives its thickness to its files; LooksLikeOutput recognises the output and its folders");
    }

    // ── 2. The calculation page ─────────────────────────────────────────────────────────────────────────────────────────
    static void Page(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        var addLoop = typeof(CalcPage).GetMethods(NestSmokeData.Private).First(m => m.Name == "AddImportedPartsAsync");
        var savedRows = SharedState.CalcRows.ToList();
        var savedMachines = SharedState.Machines; var savedMaterials = SharedState.Materials; var savedSettings = SharedState.Settings;
        string savedMachine = SharedState.SelectedMachineId, savedGroup = SharedState.SelectedMaterialGroup, savedMark = SharedState.SelectedMaterialMark;
        string savedTemper = SharedState.SelectedMaterialTemper;
        double? savedThickness = SharedState.SelectedThicknessMm;
        using var log = NestSmokeData.TemporaryLog();
        SharedState.SelectedMachineId = string.Empty;
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var rows = (ObservableCollection<CalcRowItem>)NestSmokeData.Get(calc, "_rows")!;
        rows.Clear();
        try
        {
            MaterialConfig Mat(string mark, double thickness) => new() { Key = $"must_teras__{mark}__{thickness:0.##}".ToLowerInvariant(), Name = $"{thickness:0.##} {mark}",
                Group = "must_teras", Mark = mark, ThicknessMm = thickness, Density = 7.85, PricePerKg = 1.5 };
            SharedState.Machines = new List<MachineConfig> { new() { Id = "disc", Name = "8kW Disc", SetupTimeMin = 0.3, HourlyRate = 120, BedWidthMm = 3000, BedHeightMm = 1500, Enabled = true, Visible = true } };
            SharedState.Materials = new List<MaterialConfig> { Mat("S355", 5), Mat("S355", 8), Mat("S235", 10) };   // 2.7.30: S235 without 8 mm, so the grade change clears the choice
            SharedState.Settings = new AppSettings { OperatorHourlyRate = 0, OverheadPct = 10, MarginPct = 20, TotalTimeInPrice = false, ShowPricing = true };
            SharedState.SelectedMaterialTemper = string.Empty;
            SharedState.SelectedMaterialGroup = "Must teras"; SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedThicknessMm = null;
            calc.OnConfigLoaded();
            var markCombo = (ComboBox)calc.FindName("CbMaterialMark")!;
            var thicknessCombo = (ComboBox)calc.FindName("CbMaterialVariant")!;
            string Selected() => thicknessCombo.SelectedItem as string ?? "";
            string? MissingText() => (string?)NestSmokeData.Invoke(calc, "MissingThicknessText");
            var getMaterial = typeof(CalcPage).GetMethod("GetMaterialForRow", NestSmokeData.Private)!;
            MaterialConfig? MaterialOf(CalcRowItem row) => (MaterialConfig?)getMaterial.Invoke(calc, new object[] { row });
            // Jüri 03.11: punane ääris on teema võti Theme.Named.DangerBrush (enne koodis Crimson).
            bool Red() => thicknessCombo.BorderBrush is SolidColorBrush b && Application.Current.TryFindResource("Theme.Named.DangerBrush") is SolidColorBrush danger && b.Color == danger.Color;
            check(Selected() == NoThickness && MissingText() == "paksus", $"empty table without a thickness: the requirement asks for the thickness ('{MissingText()}')");

            // Rows: a sorter row of 5 mm (folder), a Paksuseta row and an ordinary DXF row; nothing selected.
            var labelled = Parsed("A1", 1); var bare = Parsed("C3", 2); var plain = Parsed("P", 3);
            var applyEntry = typeof(CalcPage).GetMethod("ApplySorterEntry", NestSmokeData.Private)!;
            applyEntry.Invoke(null, new object[] { new SorterOutputEntry(labelled.File, "A1", 2, 5, Array.Empty<ImportDiagnostic>()), labelled.Result });
            applyEntry.Invoke(null, new object[] { new SorterOutputEntry(bare.File, "C3", 4, null,
                new[] { new ImportDiagnostic(ImportSeverity.Info, "SORTER_NO_THICKNESS", "kaust Paksuseta: paksus puudub, vali paksus") }), bare.Result });
            var failed = new List<(string File, string Error)>();
            var task = (Task)addLoop.Invoke(calc, new object?[] { new List<(string, DxfParseResult)> { labelled, bare, plain }, failed, null })!;
            NestSmokeData.PumpUntil(() => task.IsCompleted, 60);
            check(task.IsCompletedSuccessfully && rows.Count == 3, $"three rows added ({rows.Count}, failed {failed.Count})");
            if (rows.Count != 3) return;
            CalcRowItem a1 = rows[0], c3 = rows[1], p = rows[2];
            check(a1.Name == "A1" && a1.Quantity == 2 && a1.Thickness == 5 && FinalCheckInputBuilder.HasOwnThickness(a1) && !a1.ThicknessMissing
                  && FinalCheckInputBuilder.MetaString(a1.SourceMeta, FinalCheckInputBuilder.OwnThicknessOriginKey) == "folder",
                $"the sorter row keeps its folder thickness 5 mm as its own (name, quantity 2), origin folder: {a1.Name}/{a1.Quantity}/{a1.Thickness}");
            check(c3.Name == "C3" && c3.Quantity == 4 && c3.Thickness == 0 && c3.ThicknessMissing && !FinalCheckInputBuilder.HasOwnThickness(c3) && p.Thickness == 0 && p.ThicknessMissing,
                "the Paksuseta row and the ordinary DXF row stay without a thickness (0, red): the program chooses none");
            check(Red() && MissingText() == "paksus (2 detailil)", $"two of three rows lack a thickness: the combo is red and the requirement names 2 parts ('{MissingText()}')");

            // The general choice fills only the rows without their own thickness.
            thicknessCombo.SelectedItem = "8 mm";
            check(a1.Thickness == 5 && c3.Thickness == 8 && p.Thickness == 8 && MissingText() == null && !Red(),
                $"8 mm selected: the 5 mm sorter row is not overwritten, the others get 8 mm, nothing is missing ({a1.Thickness}/{c3.Thickness}/{p.Thickness})");
            check(MaterialOf(a1)?.ThicknessMm == 5 && MaterialOf(p)?.ThicknessMm == 8, "the sorter row is priced with the 5 mm entry, the others with the 8 mm entry");

            // The operator types a thickness into a row: it becomes that part's own (manual).
            p.ThicknessMm = 5;
            calc.GetType().GetMethod("OnRowThicknessEdited", NestSmokeData.Private)!.Invoke(calc, new object[] { p });
            check(FinalCheckInputBuilder.HasOwnThickness(p) && FinalCheckInputBuilder.MetaString(p.SourceMeta, FinalCheckInputBuilder.OwnThicknessOriginKey) == "manual" && MaterialOf(p)?.ThicknessMm == 5,
                "a thickness typed into the row is the part's own (origin manual) and prices the row with that entry (it used to price it with the selected 8 mm)");
            var gridColumn = ((DataGrid)calc.FindName("PartsGrid")!).Columns.OfType<DataGridBoundColumn>().First(c => (c.Header as string) == "Paksus mm");
            check((bool)calc.GetType().GetMethod("IsThicknessColumn", NestSmokeData.Private)!.Invoke(null, new object?[] { gridColumn })!,
                "the edit of the 'Paksus mm' column is recognised as a thickness edit");

            // Another grade without the selected 8 mm: the selection is cleared; own thicknesses stay, the others become 0 again.
            markCombo.SelectedItem = "S235";
            check(Selected() == NoThickness && a1.Thickness == 5 && p.Thickness == 5 && c3.Thickness == 0 && MissingText() == "paksus (1 detailil)",
                $"another grade: the own 5 mm rows stay, the row without its own thickness is 0 again ({a1.Thickness}/{p.Thickness}/{c3.Thickness}, '{MissingText()}')");
            check(MaterialOf(a1) == null, "S235 has no 5 mm entry: the sorter row has no material (no price; never another thickness)");
            NestSmokeData.Invoke(calc, "RefreshStepLiveNotes");
            check(a1.ImportDiagnostics.Contains("5 mm kirjet ei ole") && !a1.ImportDiagnostics.Contains("STEP-i paksus"),
                $"the live note of the sorter row says the entry is missing, without the STEP-only text ('{a1.ImportDiagnostics}')");
            FinalCheckInputBuilder.SetOwnThickness(c3, 8, FinalCheckInputBuilder.OwnThicknessManual);
            check(MissingText() == null && Selected() == NoThickness,
                "every row has its own thickness: the requirement is met without a general thickness");
            NestSmokeData.Invoke(calc, "UpdateThicknessHint");
            check(!Red(), "every row has a thickness: the combo is not red although no general thickness is selected");

            // The project file keeps the own thickness (SourceMeta as JSON numbers).
            var meta = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(a1.SourceMeta))!;
            var reopened = new CalcRowItem { Name = "A1", Thickness = 5, SourceType = a1.SourceType, SourceMeta = meta };
            check(FinalCheckInputBuilder.HasOwnThickness(reopened) && !FinalCheckInputBuilder.HasOwnThickness(new CalcRowItem { Thickness = 0, SourceMeta = meta }),
                "after save and open (JSON) the row still has its own thickness; a row of 0 mm never counts as having one");

            // ── 3. The folder import through the page ──────────────────────────────────────────────────────────────────
            rows.Clear();
            SharedState.SelectedMaterialMark = "S355"; markCombo.SelectedItem = "S355";
            string output = Path.Combine(dir, "valjund");
            Directory.CreateDirectory(Path.Combine(output, "5mm")); Directory.CreateDirectory(Path.Combine(output, "Paksuseta")); Directory.CreateDirectory(Path.Combine(dir, "tyhi"));
            WriteDxf(Path.Combine(output, "5mm", "P1_3TK.dxf"), 20, 10);
            WriteDxf(Path.Combine(output, "Paksuseta", "P2.dxf"), 30, 15);
            var messages = new List<string>();
            StepImportHooks.Message = (text, title, icon) => messages.Add(text);
            StepImportHooks.ConfirmUnits = read => true;
            try
            {
                var import = typeof(CalcPage).GetMethod("ImportSorterFolderAsync", NestSmokeData.Private)!;
                bool Import(string folder)
                {
                    Task<bool>? started = null;
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,
                        new Action(() => started = (Task<bool>)import.Invoke(calc, new object[] { folder })!));
                    NestSmokeData.PumpUntil(() => started != null && started.IsCompleted, 120);
                    return started is { IsCompletedSuccessfully: true } t && t.Result;
                }
                check(!Import(Path.Combine(dir, "tyhi")) && messages.Count == 1 && messages[0].Contains("ei ole DXF-faile") && rows.Count == 0,
                    $"an empty folder: a message, no rows ({messages.Count})");
                bool ok = Import(output);
                var r1 = rows.FirstOrDefault(r => r.Name == "P1"); var r2 = rows.FirstOrDefault(r => r.Name == "P2");
                check(ok && rows.Count == 2 && r1 is { Quantity: 3, Thickness: 5 } && FinalCheckInputBuilder.HasOwnThickness(r1) && r2 is { Quantity: 1, Thickness: 0, ThicknessMissing: true }
                      && Math.Abs(r1.Width - 20) < 0.01 && messages.Count == 1,
                    $"the sorter folder: P1 from 5mm with quantity 3 and its own 5 mm, P2 from Paksuseta without a thickness (red), no summary box ({rows.Count}: {string.Join(", ", rows.Select(r => $"{r.Name}/{r.Quantity}/{r.Thickness}"))})");
                check(r2 != null && r2.ImportDiagnostics.Contains("Paksuseta") && r2.ImportDiagnostics.Contains("_NTK"), $"the P2 row says it came from Paksuseta and had no quantity ('{r2?.ImportDiagnostics}')");
            }
            finally { StepImportHooks.Message = null; StepImportHooks.ConfirmUnits = null; }

            // English texts of S0.
            check(UiLanguage.Translate("📂  Korrastaja kaust", "en") == "📂  Sorter folder" && UiLanguage.Translate("Kausta ei saanud lugeda: x", "en") == "The folder could not be read: x"
                  && UiLanguage.Translate("Paksus puudub: vali paksus sellele reale või kalkulatsiooni paksus", "en").StartsWith("No thickness"),
                "the S0 texts have English translations");
        }
        finally
        {
            ((ComboBox)calc.FindName("CbMaterialMark")!).SelectedIndex = 0;
            ((ComboBox)calc.FindName("CbMaterialGroup")!).SelectedIndex = 0;
            SharedState.Settings = savedSettings; SharedState.Machines = savedMachines; SharedState.Materials = savedMaterials;
            SharedState.SelectedMaterialGroup = savedGroup; SharedState.SelectedMaterialMark = savedMark; SharedState.SelectedMaterialTemper = savedTemper;
            SharedState.SelectedThicknessMm = savedThickness; SharedState.SelectedMachineId = savedMachine;
            rows.Clear();
            foreach (var r in savedRows) rows.Add(r);
        }
    }

    static void WriteDxf(string path, double w, double h)
    {
        var doc = new netDxf.DxfDocument();
        doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
        doc.Entities.Add(new netDxf.Entities.Polyline2D(new[] { new netDxf.Entities.Polyline2DVertex(0, 0), new netDxf.Entities.Polyline2DVertex(w, 0),
            new netDxf.Entities.Polyline2DVertex(w, h), new netDxf.Entities.Polyline2DVertex(0, h) }, true));
        doc.Save(path);
    }

    /// <summary>A parsed DXF as the importer returns it: no thickness (0).</summary>
    static (string File, DxfParseResult Result) Parsed(string name, int seed)
    {
        var rings = NestSmokeData.Rings(9100 + seed);
        double w = rings[0].Max(p => p.X), h = rings[0].Max(p => p.Y);
        return ($@"C:\synteetiline\s0\{name}.dxf", new DxfParseResult { Part = new Part { Name = name, WidthMm = w, HeightMm = h, Quantity = 1, MaterialKey = "S355",
            Outlines = rings, PerimeterMm = 2 * (w + h), PierceCount = rings.Count, SourceMeta = new Dictionary<string, object> { ["AreaMm2"] = w * h } } });
    }
}
