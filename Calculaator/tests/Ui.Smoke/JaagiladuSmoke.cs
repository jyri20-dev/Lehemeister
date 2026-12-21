using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// Jüri 10.11 (jäägiladu): Nestingu lehe jäägilao nupud („Salvesta jääk lattu”, „Märgi jäägid kasutatuks”, „+ Jääk laost…”, kaardi menüü),
/// laojäägi rida Lehe formaatides ja selle salvestus projekti (partii) olekusse, inglise tõlked. Ladu on testis mälus (NestPage.RemnantStore).
/// </summary>
sealed class JaagiladuSmoke : ISmokeSection
{
    public string Title => "remnant stock on the Nesting page: save remnant, + remnant from stock, project state (Jüri 10.11)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var previousStore = NestPage.RemnantStore;
        var store = new MemoryStore();
        NestPage.RemnantStore = store;
        try
        {
            var page = (NestPage)ctx.Make(typeof(NestPage))!;
            ctx.Exercise(page);
            check(page.FindName("BtnSaveRemnant") is Button save && !save.IsEnabled && page.FindName("BtnConsumeRemnants") is Button consume
                  && consume.Visibility == Visibility.Collapsed && page.FindName("TxtActStockRemnant") is TextBlock,
                "result pane: „Salvesta jääk lattu” (disabled without a layout) and „Märgi jäägid kasutatuks” (hidden without stock remnants)");
            check(page.FindName("BtnSheetFromStock") is Button from && (from.Content as string) == "+ Jääk laost…",
                "sheet formats: „+ Jääk laost…” button");
            check(page.FindName("MiSheetSaveRemnant") is MenuItem && page.FindName("MiSheetConsumeRemnants") is MenuItem,
                "sheet card menu: „Salvesta jääk lattu…” and „Märgi jäägid kasutatuks”");

            var remnant = new StockRemnant { Id = "11111111-2222-3333-4444-555555555555", Number = "J-0012", MaterialKey = "S355-5", MaterialName = "5,0 S355",
                ThicknessMm = 5, WidthMm = 1500, HeightMm = 800, Status = StockRemnantStatus.Reserved, ReservedFor = "Smoke #a1b2c3", Revision = 2 };
            // Teise töö võetud jääk (laos reserveeritud teisele): projekti avamisel eemaldatakse Lehe formaatidest.
            var taken = new StockRemnant { Id = "22222222-2222-3333-4444-555555555555", Number = "J-0013", MaterialKey = "S355-5", ThicknessMm = 5,
                WidthMm = 900, HeightMm = 600, Status = StockRemnantStatus.Reserved, ReservedFor = "Smoke #a1b2c3", Revision = 1 };
            store.Items.Add(remnant.Clone());
            var other = taken.Clone(); other.ReservedFor = "Teine töö #ffffff"; store.Items.Add(other);
            page.ImportProjectNestingState(new ProjectNestingState
            {
                StockRemnants = new() { remnant, taken },
                Sheets = new() { new ProjectNestingSheet { Index = 0, Width = 1500, Height = 800, SheetName = "Jääk J-0012", RepeatCount = 3,
                    StockRemnantId = remnant.Id, StockRemnantNumber = "J-0012" } },
            });
            var rows = (page.FindName("SheetSizeList") as ListView)?.ItemsSource as IEnumerable<NestPage.SheetSizeItem>;
            check(rows != null && rows.Any(r => r.Remnant?.Id == remnant.Id && r.Material.StartsWith("Jääk J-0012", StringComparison.Ordinal) && r.LengthText == "1500 mm")
                  && !rows.Any(r => r.Remnant?.Id == taken.Id),
                "sheet formats list: the stock remnant row „Jääk J-0012” (1500 × 800 mm); J-0013 reserved for another job is removed when the project opens");
            var state = page.ExportProjectNestingState();
            check(state.StockRemnants is { Count: 1 } list && list[0].Id == remnant.Id && state.Sheets.Count == 1 && state.Sheets[0].StockRemnantId == remnant.Id
                  && state.Sheets[0].StockRemnantNumber == "J-0012" && state.Sheets[0].RepeatCount == 1,
                "project state: the chosen stock remnants and the remnant sheet mark are saved (a remnant sheet is never repeated)");
            check(state.StockRemnants![0].ReservedFor == "Smoke #a1b2c3", "project state keeps this job's reservation of the remnant");
            page.ImportProjectNestingState(null);
            check(page.ExportProjectNestingState().StockRemnants == null, "a new batch/project starts without stock remnants");

            check(UiLanguage.Translate("+ Jääk laost…", "en") == "+ Remnant from stock…" && UiLanguage.Translate("Salvesta jääk lattu", "en") == "Save remnant to stock"
                  && UiLanguage.Translate("Märgi jäägid kasutatuks", "en") == "Mark remnants as used" && UiLanguage.Translate("Salvesta jääk lattu…", "en") == "Save remnant to stock…",
                "English: + Remnant from stock…, Save remnant to stock, Mark remnants as used");
        }
        finally { NestPage.RemnantStore = previousStore; }
    }

    /// <summary>Mälus olev ladu (ei kirjuta faili ega serverisse).</summary>
    private sealed class MemoryStore : IRemnantStore
    {
        public List<StockRemnant> Items { get; } = new();
        public bool IsShared => false;
        public Task<IReadOnlyList<StockRemnant>> ListAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StockRemnant>>(Items.Select(r => r.Clone()).ToList());
        public Task<StockRemnant> AddAsync(StockRemnant remnant, CancellationToken ct = default)
        {
            var item = remnant.Clone(); item.Number = "J-" + (Items.Count + 1).ToString("0000"); Items.Add(item); return Task.FromResult(item.Clone());
        }
        public Task<StockRemnant> UpdateAsync(string id, StockRemnantChange change, CancellationToken ct = default)
        {
            var item = Items.First(r => r.Id == id);
            if (FinestSteelCalculator.Core.Geometry.StockRemnants.TransitionError(item, change) is { } error) throw new RemnantStoreException(error, 409);
            if (change.Status != null) { item.Status = change.Status; item.ReservedFor = change.Status == StockRemnantStatus.Reserved ? change.Job ?? "" : ""; }
            item.Revision++;
            return Task.FromResult(item.Clone());
        }
        public Task DeleteAsync(string id, CancellationToken ct = default) { Items.RemoveAll(r => r.Id == id); return Task.CompletedTask; }
    }
}
