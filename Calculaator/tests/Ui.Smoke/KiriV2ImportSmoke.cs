using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// Kiri v2 (Jüri 08.11): import ilma „Laetavad failid” aknata (ühik mm, kogus 1 või failinimest), impordiaknas linnuke „Võta kogus failinimest”
/// ja mitte „Tabelist…”, Fail → Uus projekt küsimus „Projekt on salvestamata” (Salvesta / Jätka / Tühista), lisaoperatsioonide kataloog ilma
/// Monitoris puuduvate töökeskusteta (WELD, PAINT) ja detaili operatsiooni valiku stiil. Aknaid ei näidata.
/// </summary>
sealed class KiriV2ImportSmoke : ISmokeSection
{
    public string Title => "kiri v2: import without the file list, quantity from file name, unsaved project prompt, operations catalog";

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var app = typeof(CalcPage).Assembly;

        // ── 1. The file list window is gone; units are confirmed as millimetres without it ─────────────────────────────────
        check(app.GetType("FinestSteelCalculator.App.Wpf.Views.DxfUnitsDialog") == null, "the file list window (DxfUnitsDialog, „Laetavad failid”) no longer exists");
        DxfParseResult Parsed(string name, int insUnits, double w, double h) => new()
        {
            Part = new Part { Name = name, WidthMm = w, HeightMm = h, Quantity = 1 },
            Units = DxfUnitsDecision.Create(insUnits, w, h, null),
        };
        var parsed = new List<(string File, DxfParseResult Result)>
        {
            (@"C:\dxf\inch.dxf", Parsed("inch", 1, 120, 60)), (@"C:\dxf\mm.dxf", Parsed("mm", 4, 120, 60)), (@"C:\dxf\unitless.dxf", Parsed("unitless", 0, 40, 30)),
        };
        var reread = ImportUnits.ConfirmMillimetres(parsed);
        check(reread.Count == 0 && parsed.All(p => !p.Result.Units!.NeedsConfirmation || p.Result.Units.Confirmed) && parsed.All(p => p.Result.Part.WidthMm is 120 or 40),
            "import confirms every drawing unit as millimetres without a window (inch header and unitless files keep their mm size, nothing is read again)");

        // ── 2. Quantity from the file name only with the checkbox ─────────────────────────────────────────────────────────
        var apply = typeof(CalcPage).GetMethod("ApplyFileNameQuantity", Any)!;
        DxfParseResult Apply(string file, bool on)
        {
            var r = new DxfParseResult { Part = new Part { Name = Path.GetFileNameWithoutExtension(file), Quantity = 1 } };
            apply.Invoke(null, new object[] { file, r, on });
            return r;
        }
        var off = Apply(@"C:\dxf\detail_16TK.dxf", false);
        check(off.Part.Quantity == 1 && off.Part.Name == "detail_16TK", "checkbox off: every file is imported with quantity 1 and its own name");
        var end = Apply(@"C:\dxf\detail_16TK.dxf", true);
        check(end.Part.Quantity == 16 && end.Part.Name == "detail" && end.Part.SourceMeta["quantity_from_filename"] is 16,
            "checkbox on: detail_16TK.dxf → 16; the suffix is removed from the row name as before");
        var middle = Apply(@"C:\dxf\plaat-4 pcs v2.dxf", true);
        check(middle.Part.Quantity == 4 && middle.Part.Name == "plaat-4 pcs v2", "checkbox on: the quantity is found in the middle of the name (plaat-4 pcs v2.dxf → 4, name kept)");
        var cyr = Apply(@"C:\dxf\osa 3шт.dxf", true);
        var none = Apply(@"C:\dxf\A2TK.dxf", true);
        check(cyr.Part.Quantity == 3 && none.Part.Quantity == 1 && none.Part.Name == "A2TK", "checkbox on: „osa 3шт” → 3; „A2TK” has no quantity → 1");

        // ── 3. The import window: checkbox, no „Tabelist…” ─────────────────────────────────────────────────────────────────
        var machine = new MachineConfig { Id = "m1", Name = "Laser 1", MonitorCode = "LASER1" };
        var plans = new List<WorkPlan> { new() { Name = "0. LASER1", MachineId = "m1" } };
        var materials = new List<MaterialConfig> { new() { Key = "s355-5", Group = "must_teras", Mark = "S355", ThicknessMm = 5 } };
        var dialogType = app.GetType("FinestSteelCalculator.App.Wpf.Views.ImportPartsDialog")!;
        var build = dialogType.GetMethod("Build", Any)!;
        var prefField = typeof(ImportPreferences).GetField("_quantityFromFileName", Any)!;
        string? oldLocal = Environment.GetEnvironmentVariable("CALCULAATOR_LOCAL_JSON");
        string localJson = Path.Combine(Path.GetTempPath(), "kiri-v2-local-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        object? oldPref = prefField.GetValue(null);
        try
        {
            Environment.SetEnvironmentVariable("CALCULAATOR_LOCAL_JSON", localJson);
            File.WriteAllText(localJson, "{ \"quantity_from_file_name\": true }");
            prefField.SetValue(null, null);
            object?[] args = { null, 3, plans, materials, new List<MachineConfig> { machine }, null, "m1", "s355-5", "", null };
            var win = (Window?)build.Invoke(null, args);
            check(win != null, "import window builds off-screen");
            if (win != null)
            {
                var items = Logical(win).ToList();
                var box = items.OfType<CheckBox>().FirstOrDefault(c => c.Name == "ChkQuantityFromFileName");
                check(box != null && Equals(box.Content, "Võta kogus failinimest") && box.IsChecked == true,
                    "import window: checkbox „Võta kogus failinimest” is shown and follows this computer's setting (local.json)");
                check(!items.OfType<Button>().Any(b => (b.Content as string ?? "").StartsWith("Tabelist", StringComparison.Ordinal)),
                    "import window: the „Tabelist…” button (quantities from a table per batch) is gone");
            }
            prefField.SetValue(null, null);
            File.WriteAllText(localJson, "{ }");
            var editWin = (Window?)build.Invoke(null, new object?[] { null, 0, plans, materials, new List<MachineConfig> { machine }, null, "m1", "s355-5", "", null });
            check(editWin != null && !Logical(editWin).OfType<CheckBox>().Any(c => c.Name == "ChkQuantityFromFileName"),
                "batch edit (no files): no quantity checkbox");
            check(!ImportPreferences.QuantityFromFileName, "default: quantity from the file name is off (quantity 1)");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CALCULAATOR_LOCAL_JSON", oldLocal);
            prefField.SetValue(null, oldPref);
            try { File.Delete(localJson); } catch (IOException) { }
        }

        // ── 4. File → New project: „Projekt on salvestamata” with Salvesta / Jätka / Tühista ────────────────────────────────
        var prompt = app.GetType("FinestSteelCalculator.App.Wpf.Views.UnsavedProjectDialog")!;
        var buildPrompt = prompt.GetMethod("Build", Any)!;
        var promptArgs = new object?[] { null, "Uus projekt", null };
        var promptWin = (Window)buildPrompt.Invoke(null, promptArgs)!;
        var promptItems = Logical(promptWin).ToList();
        Button? Named(string name) => promptItems.OfType<Button>().FirstOrDefault(b => b.Name == name);
        var save = Named("BtnUnsavedSave"); var cont = Named("BtnUnsavedContinue"); var cancel = Named("BtnUnsavedCancel");
        check(promptWin.Title == "Uus projekt" && promptItems.OfType<TextBlock>().Any(t => t.Text == "Projekt on salvestamata"),
            "New project prompt: title „Uus projekt”, text „Projekt on salvestamata”");
        check(Equals(save?.Content, "Salvesta") && Equals(cont?.Content, "Jätka") && Equals(cancel?.Content, "Tühista") && cancel!.IsCancel && save!.IsDefault,
            "New project prompt: buttons Salvesta (default), Jätka and Tühista (Esc)");
        var answer = (Delegate)promptArgs[2]!;
        check(answer.DynamicInvoke()!.ToString() == "Cancel", "New project prompt: closing without a choice cancels the command");

        // ── 5. Operations catalog without the work centres that Monitor does not have ───────────────────────────────────────
        var catalog = OperationCatalog.Load();
        check(catalog.Count > 0 && !catalog.Any(e => e.Code is "WELD" or "PAINT"), $"operations catalog: no WELD/PAINT ({string.Join(", ", catalog.Select(e => e.Code))})");
        check(OperationCatalogRules.IsRetiredDefault("WELD", "Keevitus") && !OperationCatalogRules.IsRetiredDefault("WELD", "Keevitus (oma)"),
            "operations catalog: the shipped WELD/PAINT entries are hidden, a user's own renamed entry stays");
        var opsDialog = new OperationsDialog("Detail", new List<PartOperation>());
        var opsList = (ListBox)opsDialog.FindName("CatalogList");
        check(opsList.ItemsSource is System.Collections.IEnumerable en && en.Cast<OperationTemplate>().Any() && !en.Cast<OperationTemplate>().Any(t => t.Code is "WELD" or "PAINT"),
            "Lisatööd dialog catalog: no WELD/PAINT");

        // ── 6. Selected operation of every selected part is clearly visible (theme style) ──────────────────────────────────
        check(Application.Current?.TryFindResource("PartStepItemStyle") is Style { TargetType: var t } && t == typeof(ListBoxItem),
            "parts list: the operation rows use PartStepItemStyle (accent background for the selected operation of each selected part)");
    }

    static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var d in Logical(child)) yield return d;
    }
}
