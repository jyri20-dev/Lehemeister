using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClosedXML.Excel;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.16 (w2-total-ui, spetsifikatsioon ptk 3) töö koguaeg kasutajaliideses: Kalkulatsiooni kaardid „Masina aeg” / „KOGUAEG”
/// (= JobTime.TotalMin, Jüri jaotus vihjes, klõps avab lõppkontrolli), hinnajaotuse plokk „Aeg tüki kohta”, hind lülitiga
/// total_time_in_price (väljas → sama mis ilma teenuseta, sees → kasvab), Nestingu statistika read, PDF read ja leht „TÖÖ KOGUAEG”,
/// Kalkulatsiooni Excel (Table p. 1 lülitiga väljas rakkude kaupa identne MonitorSheetWriter-iga, uus inimfaktori overload,
/// Kokkuvõte ja Hinnajaotus), pakkumise ehitus (klient, 3 aega, mudel, lõppkontrolli värav), HumanFactor = null → 2.7.15 tekstid,
/// tõlked. Sünteetiline töö: masin disc, HumanFactorConfig.Defaults(), T2 read 10 × 1000×1000×10 must teras, CutTimeMin 1,0.
/// </summary>
sealed class TotalTimeSmoke : ISmokeSection
{
    public string Title => "total job time (töö koguaeg): cards, breakdown, price switch, nesting stats, PDF, Excel, quotes";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var dxf = (IDxfImportService)ctx.Services[typeof(IDxfImportService)];
        var quoteRepo = (QuoteRepository)ctx.Services[typeof(QuoteRepository)];

        // Salvestatud olek: jaotis ei tohi jätta jälgi teistele.
        var savedMachines = SharedState.Machines;
        var savedMaterials = SharedState.Materials;
        var savedSettings = SharedState.Settings;
        var savedHumanFactor = SharedState.HumanFactor;
        var savedRows = SharedState.CalcRows.ToList();
        var savedSheets = SharedState.NestSheets;
        string savedMachineId = SharedState.SelectedMachineId, savedClient = SharedState.SelectedClientName;
        string savedGroup = SharedState.SelectedMaterialGroup, savedMark = SharedState.SelectedMaterialMark;
        double? savedThickness = SharedState.SelectedThicknessMm;
        var savedGate = FinalCheckHooks.Gate;
        var savedManual = FinalCheckHooks.ManualOpen;
        try
        {
            var disc = new MachineConfig { Id = "disc", Name = "8kW Disc", SetupTimeMin = 0.3, HourlyRate = 120, GasHourlyRate = 10, ConsumablesHourlyRate = 5,
                ActivityFactorPct = 100, BedWidthMm = 3000, BedHeightMm = 1500, RapidSpeedMmMin = 60000, Enabled = true, Visible = true };
            var s355 = new MaterialConfig { Key = "must_teras__s355__10", Name = "10 S355", Group = "must_teras", Mark = "S355", ThicknessMm = 10, Density = 7.85, PricePerKg = 1.2 };
            SharedState.Machines = new List<MachineConfig> { disc };
            SharedState.Materials = new List<MaterialConfig> { s355 };
            SharedState.SelectedMachineId = "disc";
            SharedState.SelectedClientName = "";
            SharedState.SelectedMaterialGroup = SharedState.SelectedMaterialMark = string.Empty;
            SharedState.SelectedThicknessMm = null;
            SharedState.NestSheets = Array.Empty<NestSheet>();
            SharedState.Settings = new AppSettings { OperatorHourlyRate = 0, OverheadPct = 10, MarginPct = 20, TotalTimeInPrice = false, MonitorCompanyName = "Smoke OÜ", ShowPricing = true };
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            FinalCheckHooks.Gate = null;
            FinalCheckHooks.ManualOpen = null;
            SharedState.CalcRows.Clear();
            var t2 = new CalcRowItem { Id = "t2", Name = "T2", Width = 1000, Height = 1000, Thickness = 10, Quantity = 10, Area = 1_000_000, Perimeter = 4000,
                PierceCount = 1, MaterialKey = s355.Key, CutTimeMin = 1.0, WeightKg = 78.5 };
            SharedState.CalcRows.Add(t2);
            var expected = JobTimeService.Current()!;
            check(Math.Abs(expected.HumanMin - 53.0) < 1e-9 && expected.SheetsEstimated && expected.SheetsCount == 4 && expected.Mode == "weighted" && !expected.Confirmed,
                $"synthetic T2 job: JobTimeService.Current() = 4 estimated sheets, human factor 53,0 min, machine {expected.MachineMin:0.###} min, total {expected.TotalMin:0.###} min");

            // ── Kaardid ──────────────────────────────────────────────────────────────────────────────────────────────
            var calc = new CalcPage(dxf);
            calc.OnConfigLoaded();   // masina ja materjali valikud SharedState'ist (nagu MainWindow pärast konfiguratsiooni laadimist)
            ctx.Exercise(calc);
            t2.CutTimeMin = 1.0;     // masinavalik arvutas rea PricingService'iga; kaardid T2 vektoriga (lõikeaeg 1,0 min/tk)
            Invoke(calc, "RefreshSummary");
            var lblMachine = (TextBlock)calc.FindName("LblMachineTime");
            var lblTotal = (TextBlock)calc.FindName("LblTotalTime");
            var txtMachine = (TextBlock)calc.FindName("TxtCutTime");
            var txtTotal = (TextBlock)calc.FindName("TxtTotalTime");
            var cardTotal = (Border)calc.FindName("CardTotalTime");
            var cardMachine = (Border)calc.FindName("CardMachineTime");
            var cards = (System.Windows.Controls.Primitives.UniformGrid)calc.FindName("SummaryCardsGrid");
            check(lblMachine.Text == "Masina aeg" && lblTotal.Text == "Koguaeg" && cards.Children.Count == 6 && cards.Columns == 6,
                $"calculation page: cards „Masina aeg” and „KOGUAEG” exist (6 cards, {cards.Columns} columns)");
            SharedState.Settings.ShowPricing = false;
            calc.ApplyPricingVisibility();          // seab kuue kaardiga 6 / 4 (integraator); partial (Columns kuulaja) hoiab sama arvu
            int hiddenColumns = cards.Columns;
            SharedState.Settings.ShowPricing = true;
            calc.ApplyPricingVisibility();
            check(hiddenColumns == 4 && cards.Columns == 6, $"calculation page: pricing hidden → 4 columns, shown → 6 (was {hiddenColumns} / {cards.Columns})");
            check(txtTotal.Text == JobTimeText.Min(expected.TotalMin) && txtMachine.Text == JobTimeText.Min(expected.MachineMin) && txtTotal.Text == "65,2 min",
                $"calculation page: „KOGUAEG” = JobTime.TotalMin ({txtTotal.Text}), „Masina aeg” = MachineMin ({txtMachine.Text})");
            string hint = cardTotal.ToolTip as string ?? "";
            string[] jyri = { "Masina lõikeaeg", "Lehe otsimine ja ettevalmistus", "Lehe peale panemine", "Lehe mahavõtt", "Restvõre eemaldamine", "Laua ja lehe koristamine", "Detailide käsitsemine (sh abivahend)" };
            var positions = jyri.Select(l => hint.IndexOf(l + ":", StringComparison.Ordinal)).ToList();
            check(positions.All(p => p >= 0) && positions.SequenceEqual(positions.OrderBy(p => p)),
                "calculation page: the KOGUAEG hint lists Jüri's members in his order with his labels");
            check(hint.Contains("Puhas lõikeaeg:") && hint.Contains("Lehe tsükkel") && hint.Contains("Detailidevaheline aeg:") && hint.Contains("Seadistus:")
                  && hint.Contains(HumanFactorModel.NotePickOnPallet) && hint.Contains("≈ hinnang, nestimata (3000×1500)") && hint.Contains("hinnang, kinnitamata")
                  && hint.Contains("läbilaskeaeg") && hint.Contains("inimminutid") && hint.Contains("Klõps: lõppkontroll"),
                "calculation page: the hint has the 4 machine lines, the pick_on_pallet note, „≈ hinnang, nestimata (<formaat>)”, „hinnang, kinnitamata”, throughput and person minutes");
            check((cardMachine.ToolTip as string ?? "").StartsWith("Masina aeg: ") && (cardMachine.ToolTip as string)!.Contains("Puhas lõikeaeg: 10,0 min"),
                "calculation page: the MASINA AEG hint has the machine lines");
            check(t2.HumanMinPerPiece == expected.PerPartShare("t2").HumanMinPerPiece && t2.MachineExtraMinPerPiece == expected.PerPartShare("t2").MachineExtraMinPerPiece
                  && Math.Abs(t2.TotalMinPerPiece - (1.0 + t2.MachineExtraMinPerPiece + t2.HumanMinPerPiece)) < 1e-9 && t2.TotalMinPerPieceStr == $"{t2.TotalMinPerPiece:0.00}",
                $"calculation row: HumanMinPerPiece / MachineExtraMinPerPiece / TotalMinPerPiece filled from PerPartShare ({t2.HumanMinPerPieceStr} / {t2.MachineExtraMinPerPieceStr} / {t2.TotalMinPerPieceStr})");
            int opened = 0;
            FinalCheckHooks.ManualOpen = () => opened++;
            cardTotal.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            cardMachine.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            FinalCheckHooks.ManualOpen = null;
            check(opened == 2, "calculation page: a click on the KOGUAEG / MASINA AEG card opens the final check (FinalCheckHooks.ShowManual)");

            // ── Hinnajaotus: AEG TÜKI KOHTA (RecalcAll arvutab lõikeaja PricingService'ist; osad tüki kohta ei sõltu lõikeajast) ──
            Invoke(calc, "RecalcAll");
            double priceWithService = t2.UnitPrice;
            var withService = t2.LastResult!;
            Invoke(calc, "ShowBreakdown", t2);
            var share = expected.PerPartShare("t2");
            var cutPiece = (TextBlock)calc.FindName("TxtBreakCutTimePiece");
            var extraPiece = (TextBlock)calc.FindName("TxtBreakMachineExtraPiece");
            var humanPiece = (TextBlock)calc.FindName("TxtBreakHumanPiece");
            var totalPiece = (TextBlock)calc.FindName("TxtBreakTotalPiece");
            var lastRes = t2.LastResult;
            check(lastRes != null && cutPiece.Text == $"{lastRes.CutTimeMin:0.00} min" && extraPiece.Text == $"{share.MachineExtraMinPerPiece:0.00} min"
                  && humanPiece.Text == $"{share.HumanMinPerPiece:0.00} min" && totalPiece.Text == $"{lastRes.CutTimeMin + share.MachineExtraMinPerPiece + share.HumanMinPerPiece:0.00} min"
                  && ((TextBlock)calc.FindName("LblPerPieceTime")).Text == "Aeg tüki kohta",
                $"breakdown panel: „Aeg tüki kohta” = net cutting time {cutPiece.Text}, machine extras/pc {extraPiece.Text}, human factor/pc {humanPiece.Text}, total/pc {totalPiece.Text}");
            var legacyLabel = (TextBlock)calc.FindName("LblBreakHumanFactor");
            check(legacyLabel.Text == "Inimfaktor" && legacyLabel.Visibility == Visibility.Collapsed,
                "breakdown panel: the 2.7.15 „Inimfaktor” row (s/pc) stays for legacy machines and is hidden without part handling time");
            // Rea valiku tühistamine (PartsGrid_SelectionChanged → ClearBreakdown) tühjendab ka ploki „Aeg tüki kohta” (integraator, w2-total-ui p 7).
            var perPiecePanel = (FrameworkElement)calc.FindName("PerPieceTimePanel");
            Invoke(calc, "ClearBreakdown");
            check(cutPiece.Text == "—" && extraPiece.Text == "—" && humanPiece.Text == "—" && totalPiece.Text == "—" && perPiecePanel.ToolTip == null
                  && ((TextBlock)calc.FindName("TxtBreakTotal")).Text == "—",
                "breakdown panel: clearing the breakdown (row selection cleared) also clears „Aeg tüki kohta” and its hint");
            Invoke(calc, "ShowBreakdown", t2);
            check(totalPiece.Text == $"{lastRes!.CutTimeMin + share.MachineExtraMinPerPiece + share.HumanMinPerPiece:0.00} min" && perPiecePanel.ToolTip is string,
                "breakdown panel: showing the row again fills „Aeg tüki kohta” back");

            // ── Hind: lüliti väljas → sama mis ilma teenuseta; sees → kasvab (tunnihind 30 €/h) ─────────────────────
            SharedState.HumanFactor = null;
            Invoke(calc, "RecalcAll");
            double priceWithout = t2.UnitPrice;
            var contours = (IReadOnlyList<ContourInfo>?)typeof(CalcPage).GetMethod("ContoursFor", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(null, new object[] { t2 });
            var direct = PricingService.Calculate(t2.Width, t2.Height, t2.Area, t2.Perimeter, t2.Thickness, t2.PierceCount, t2.Quantity, s355, disc, SharedState.Settings,
                SharedState.Technologies, SharedState.CutTimeCalibration, SharedState.SelectedCutGas, SharedState.CuttingParameters, contours, SharedState.TruTopsRules);
            check(priceWithService == priceWithout && priceWithout == direct.TotalPriceEur && withService.ExtraMachineMin == 0 && withService.ExtraPersonMin == 0
                  && withService.OperatorCostEur == direct.OperatorCostEur && priceWithout > 0,
                $"price: total_time_in_price off → unit price {priceWithout:0.0000} € is the same with and without the service and equals PricingService.Calculate");
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            SharedState.Settings = new AppSettings { OperatorHourlyRate = 30, OverheadPct = 10, MarginPct = 20, TotalTimeInPrice = false, MonitorCompanyName = "Smoke OÜ" };
            Invoke(calc, "RecalcAll");
            double price30Off = t2.UnitPrice;
            var res30Off = t2.LastResult!;
            SharedState.Settings.TotalTimeInPrice = true;
            Invoke(calc, "RecalcAll");
            double price30On = t2.UnitPrice;
            var res30On = t2.LastResult!;
            var job30 = JobTimeService.Current()!;
            var share30 = job30.PerPartShare("t2");
            var manual = PricingService.ApplyQuantityCosts(res30Off.Clone(), t2.Quantity, disc, SharedState.Settings,
                Math.Max(0, share30.MachineExtraMinPerPiece - disc.SetupTimeMin / t2.Quantity), share30.PersonMinPerPiece, 100, 0);
            check(price30On > price30Off && price30On == manual.TotalPriceEur && res30On.ExtraPersonMin == Math.Round(share30.PersonMinPerPiece, 4)
                  && res30On.ExtraMachineMin == Math.Round(share30.MachineExtraMinPerPiece - disc.SetupTimeMin / t2.Quantity, 4)
                  && res30On.OperatorCostEur > res30Off.OperatorCostEur && Math.Abs(t2.TotalPrice - price30On * t2.Quantity) < 1e-6,
                $"price: total_time_in_price on (30 €/h) → unit price {price30Off:0.0000} → {price30On:0.0000} € = ApplyQuantityCosts with PersonMinPerPiece {share30.PersonMinPerPiece:0.###} and machine extras without setup {res30On.ExtraMachineMin:0.###} min/pc");
            Invoke(calc, "ShowBreakdown", t2);
            var txtBreakTotal = (TextBlock)calc.FindName("TxtBreakTotal");
            var opHint = (calc.FindName("TxtBreakOperator") as TextBlock)?.ToolTip as string ?? "";
            // Vihje liikmed on need arvud, millest OperatorCostWithPerson kulu arvutab: masinaaeg (lõikeaeg + seadistus/kogus) ja masina lisad eraldi.
            string opMachine = $"masinaaeg {res30On.CutTimeMin + res30On.SetupTimeMin:0.###} + masina lisad {res30On.ExtraMachineMin:0.###} min/tk";
            check(txtBreakTotal.Text == $"{price30On:0.00} €" && opHint.Contains("koguaeg hinnas") && opHint.Contains("inimminutid") && opHint.Contains(opMachine)
                  && !opHint.Contains("masinaaeg koos lisadega"),
                $"breakdown panel with the switch on: unit price {txtBreakTotal.Text} equals the row and the operator hint shows the new formula with „{opMachine}” ('{opHint}')");
            SharedState.Settings.TotalTimeInPrice = false;
            Invoke(calc, "RecalcAll");
            check(t2.UnitPrice == price30Off && t2.LastResult!.ExtraPersonMin == 0, "price: switch back off → exactly the 2.7.15 price again");
            // Edasi jälle T2 vektor lõikeajaga 1,0 min/tk (RecalcAll arvutas PricingService'i aja).
            t2.CutTimeMin = 1.0;

            // ── HumanFactor = null → KOGUAEG = MASINA AEG, vihje „inimfaktor laadimata” ─────────────────────────────
            SharedState.HumanFactor = null;
            Invoke(calc, "RefreshSummary");
            var facade = JobTimeService.Current()!;
            check(txtTotal.Text == txtMachine.Text && txtMachine.Text == JobTimeText.Min(facade.MachineMin) && (cardTotal.ToolTip as string ?? "").Contains("inimfaktor laadimata")
                  && facade.Mode == JobTime.ModeLegacyFacade,
                $"calculation page: HumanFactor = null → KOGUAEG = MASINA AEG ({txtTotal.Text}) with the hint „inimfaktor laadimata”");
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            Invoke(calc, "RefreshSummary");

            // ── Plokita masin (id pole human_factor.json-is): kuvamiskohtades 2.7.15 kuju (aruande kõrvalekalle 2; Program.cs jaotis
            //    „human factor (inimfaktor)” ootab masinal „plain” laetud failiga „—” ja PDF-is inimfaktori rea puudumist), kuigi JobTime
            //    arvutab talle globaalsete väärtustega. Reegel on ühes kohas (JobTimeText.IsWeighted / HasHumanFactor). ──
            var noBlock = HumanFactorConfig.Defaults();
            noBlock.Machines.Remove("disc");
            SharedState.HumanFactor = noBlock;
            Invoke(calc, "RefreshSummary");
            var globalJob = JobTimeService.Current()!;
            string noBlockHint = cardTotal.ToolTip as string ?? "";
            check(globalJob.Mode == HumanFactorConfig.ModeWeighted && globalJob.HumanMin > 0 && txtTotal.Text == txtMachine.Text && txtMachine.Text == JobTimeText.Min(globalJob.MachineMin)
                  && noBlockHint.Contains("pole human_factor.json-is plokki") && !JobTimeText.IsWeighted(noBlock, disc) && !JobTimeText.HasHumanFactor(noBlock, disc),
                $"calculation page: a machine without a block in human_factor.json → KOGUAEG = MASINA AEG ({txtTotal.Text}) with the hint „pole human_factor.json-is plokki” (JobTime itself would be weighted: {globalJob.HumanMin:0.#} min)");
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            Invoke(calc, "RefreshSummary");

            // ── Nestingu statistika: hinnang ja nest ─────────────────────────────────────────────────────────────────
            var nest = (NestPage)ctx.Make(typeof(NestPage))!;
            ctx.Exercise(nest);
            var statMachine = (TextBlock)nest.FindName("TxtStatMachineTime");
            var statHuman = (TextBlock)nest.FindName("TxtStatHumanFactor");
            var statTotal = (TextBlock)nest.FindName("TxtStatTotalTime");
            var lblStatMachine = (TextBlock)nest.FindName("LblStatMachineTime");
            var lblStatTotal = (TextBlock)nest.FindName("LblStatTotalTime");
            Invoke(nest, "UpdateHumanFactorStat");
            var estimateJob = JobTimeService.For(null, SharedState.CalcRows, disc)!;
            check(lblStatMachine.Text == "Masinaaeg" && ((TextBlock)nest.FindName("LblStatHumanFactor")).Text == "Inimfaktor" && lblStatTotal.Text == "Koguaeg"
                  && lblStatMachine.Visibility == Visibility.Visible && lblStatTotal.Visibility == Visibility.Visible,
                "nesting page: statistics rows „Masinaaeg”, „Inimfaktor”, „Koguaeg” exist and are visible with the human factor loaded");
            check(statMachine.Text == JobTimeText.Min(estimateJob.MachineMin) && statHuman.Text == JobTimeText.Min(estimateJob.HumanMin) && statTotal.Text == JobTimeText.Min(estimateJob.TotalMin)
                  && statTotal.Text == "65,2 min",
                $"nesting page without a nest: rows = JobTimeService.For(estimate) ({statMachine.Text} / {statHuman.Text} / {statTotal.Text})");
            var sheets = T2Nest(t2);
            typeof(NestPage).GetField("_sheets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(nest, sheets);
            Invoke(nest, "UpdateHumanFactorStat");
            var nestJob = JobTimeService.For(sheets, SharedState.CalcRows, disc)!;
            check(!nestJob.SheetsEstimated && nestJob.SheetsCount == 4 && statMachine.Text == JobTimeText.Min(nestJob.MachineMin) && statHuman.Text == JobTimeText.Min(nestJob.HumanMin)
                  && statTotal.Text == JobTimeText.Min(nestJob.TotalMin) && (statTotal.ToolTip as string ?? "").Contains("läbilaskeaeg")
                  && (statHuman.ToolTip as string ?? "").Contains("Lehe peale panemine") && !(statTotal.ToolTip as string ?? "").Contains("hinnang, nestimata"),
                $"nesting page with a nest (4 sheets): rows = JobTimeService.For(sheets, rows, machine) ({statMachine.Text} / {statHuman.Text} / {statTotal.Text}), activities and throughput in the hints");
            SharedState.HumanFactor = null;
            Invoke(nest, "UpdateHumanFactorStat");
            check(lblStatMachine.Visibility == Visibility.Collapsed && lblStatTotal.Visibility == Visibility.Collapsed && statHuman.Text == "—"
                  && (statHuman.ToolTip as string ?? "").Contains("Masinad → Inimfaktor"),
                "nesting page: HumanFactor = null → only the 2.7.15 „Inimfaktor” row with its old text (new rows hidden)");
            SharedState.HumanFactor = noBlock;
            Invoke(nest, "UpdateHumanFactorStat");
            check(lblStatMachine.Visibility == Visibility.Collapsed && lblStatTotal.Visibility == Visibility.Collapsed && statHuman.Text == "—",
                "nesting page: a machine without a block in human_factor.json → only the 2.7.15 „Inimfaktor” row (same rule as the Program.cs „plain” machine)");
            SharedState.HumanFactor = HumanFactorConfig.Defaults();

            // ── PDF: read „Masinaaeg”, „Inimfaktor”, „Koguaeg”, leht „TÖÖ KOGUAEG”, kinnitamata märge, kliendi-PDF ──────
            string path = Path.Combine(Path.GetTempPath(), $"fscc-pdf-total-{Guid.NewGuid():N}.pdf");
            var drawn = new List<string>();
            NestingPdfExportService.DrawnTextSink = drawn;
            try
            {
                var pdfSettings = new AppSettings { HumanFactorInPdf = true };
                NestingPdfExportService.Export(path, sheets, "Näidisklient", disc.Name, 5, 10, false, pdfSettings, null, disc);
                string pdf = File.ReadAllText(path, System.Text.Encoding.Latin1);
                check(drawn.Contains("Masinaaeg: " + JobTimeText.Min(nestJob.MachineMin)) && drawn.Contains("Inimfaktor: " + JobTimeText.Min(nestJob.HumanMin))
                      && drawn.Contains("Koguaeg: " + JobTimeText.Min(nestJob.TotalMin) + " (hinnang, kinnitamata)") && drawn.Any(t => t.StartsWith("Lõikeaeg kokku: 10 min")),
                    "PDF: summary lines „Masinaaeg”, „Inimfaktor”, „Koguaeg” = JobTime with „hinnang, kinnitamata”: " + string.Join(" | ", drawn.Where(t => t.StartsWith("Masinaaeg") || t.StartsWith("Inimfaktor") || t.StartsWith("Koguaeg"))));
                check(drawn.Contains("TÖÖ KOGUAEG") && drawn.Contains("Lehe peale panemine") && drawn.Contains("Restvõre eemaldamine") && drawn.Contains("Detailide käsitsemine (sh abivahend)")
                      && drawn.Contains("Tegevus") && drawn.Contains("Ühikud") && drawn.Contains("Min") && drawn.Contains("Puhas lõikeaeg") && drawn.Contains("Inimfaktor kokku")
                      && drawn.Any(t => t.StartsWith("hinnang, kinnitamata – human_factor.json")) && drawn.Contains("4 leht") && !drawn.Contains("4 lehte"),
                    "PDF: page „TÖÖ KOGUAEG” with the compact activity table (activity, units „4 leht” like the machine lines, min) in Jüri's order and the unconfirmed note on its own line");
                check(pdf.Contains("/Count " + NestingPdfExportService.PageCount(sheets, true) + " ") && NestingPdfExportService.PageCount(sheets, true) == NestingPdfExportService.PageCount(sheets) + 1,
                    $"PDF: page count {NestingPdfExportService.PageCount(sheets, true)} = summary + „TÖÖ KOGUAEG” + sheets");
                check(!drawn.Any(t => t.StartsWith("Inimfaktor (käsitsemine)") || t.StartsWith("Lõikeaeg + inimfaktor")), "PDF: the 2.7.15 human factor lines are replaced, not doubled");
                drawn.Clear();
                var confirmed = HumanFactorConfig.Defaults();
                confirmed.UpdatedBy = "test";
                var confirmedJob = JobTime.Compute(JobInput.FromNest(sheets, new[] { t2.ToPart() }, SharedState.Materials, null), disc, confirmed);
                NestingPdfExportService.Export(path, sheets, "Näidisklient", disc.Name, 5, 10, false, pdfSettings, null, disc, confirmedJob);
                check(drawn.Contains("Koguaeg: " + JobTimeText.Min(confirmedJob.TotalMin)) && !drawn.Any(t => t.Contains("hinnang, kinnitamata")),
                    "PDF: a confirmed human_factor.json (updated_by set) → no „hinnang, kinnitamata”");
                drawn.Clear();
                NestingPdfExportService.Export(path, sheets, "Näidisklient", disc.Name, 5, 10, true, pdfSettings, null, disc);
                check(drawn.Count > 10 && !drawn.Any(t => t.StartsWith("Masinaaeg") || t.StartsWith("Koguaeg") || t.Contains("Inimfaktor") || t == "TÖÖ KOGUAEG" || t.StartsWith("Lõikeaeg kokku")),
                    "PDF: customer PDF (cutting time hidden) hides every time line and the total time page");
                drawn.Clear();
                NestingPdfExportService.Export(path, sheets, "Näidisklient", disc.Name, 5, 10, false, new AppSettings { HumanFactorInPdf = false }, null, disc);
                check(!drawn.Any(t => t.StartsWith("Masinaaeg") || t.StartsWith("Koguaeg") || t.Contains("Inimfaktor") || t == "TÖÖ KOGUAEG"),
                    "PDF: human_factor_in_pdf = false → no total time lines");
                drawn.Clear();
                var handling = new MachineConfig { Id = "hf-total", Name = "HF Total", HandlingSheetLoadMin = 2, HandlingSheetUnloadMin = 3, HandlingPerPartS = 45 };
                SharedState.HumanFactor = null;
                NestingPdfExportService.Export(path, sheets, "Näidisklient", handling.Name, 5, 10, false, pdfSettings, null, handling);
                double legacyMin = HumanFactor.JobMinutes(handling, sheets);
                check(drawn.Contains($"Inimfaktor (käsitsemine): {legacyMin.ToString("0.##", CultureInfo.CurrentCulture)} min") && drawn.Any(t => t.StartsWith("Lõikeaeg + inimfaktor: "))
                      && !drawn.Any(t => t.StartsWith("Masinaaeg") || t == "TÖÖ KOGUAEG"),
                    "PDF: HumanFactor = null → exactly the 2.7.15 lines („Inimfaktor (käsitsemine)”, „Lõikeaeg + inimfaktor”)");
                drawn.Clear();
                SharedState.HumanFactor = HumanFactorConfig.Defaults();
                NestingPdfExportService.Export(path, sheets, "Customer", disc.Name, 5, 10, false, new AppSettings { HumanFactorInPdf = true, Language = "en" }, null, disc);
                var estonianNotes = drawn.Where(t => t.EndsWith(" lehe kohta") || t.EndsWith(" tüki kohta") || t.EndsWith("detailitüübi kohta") || t.Contains("detail klassis")
                                                     || t == HumanFactorModel.NotePickOnPallet || t.Contains("käsitsi laadimine")).ToList();
                check(drawn.Any(t => t.StartsWith("Machine time: ")) && drawn.Any(t => t.StartsWith("Total time: ")) && drawn.Contains("TOTAL JOB TIME") && drawn.Contains("Sheet loading")
                      && drawn.Contains("4 sheets") && estonianNotes.Count == 0 && drawn.Any(t => t.EndsWith(" min per part type")),
                    "PDF: English total time lines and page; JobTime/HumanFactorModel notes translated (JobTimeText.NoteText)" + (estonianNotes.Count == 0 ? "" : ": " + string.Join(" | ", estonianNotes)));
            }
            finally
            {
                NestingPdfExportService.DrawnTextSink = null;
                if (File.Exists(path)) File.Delete(path);
            }

            // ── Kalkulatsiooni Excel: Table p. 1 puutumata, uus overload; Kokkuvõte ja Hinnajaotus ───────────────────
            SharedState.Settings = new AppSettings { OperatorHourlyRate = 0, OverheadPct = 10, MarginPct = 20, HumanFactorInMonitor = false, MonitorCompanyName = "Smoke OÜ" };
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            var rows = SharedState.CalcRows.ToList();
            Dictionary<string, (string, string, string, bool)> Reference(bool applyOld, MachineConfig m, HumanFactorConfig? cfg, bool newOverload)
            {
                using var wb = new XLWorkbook();
                var job = MonitorSheetWriter.FromParts(rows.Select(r => r.ToPart()).ToList(), sheets, SharedState.Materials, m, "Smoke OÜ");
                if (applyOld) MonitorSheetWriter.ApplyHumanFactor(job, m);
                if (newOverload) MonitorSheetWriter.ApplyHumanFactor(job, m, cfg);
                MonitorSheetWriter.Write(wb, job);
                return Cells(wb);
            }
            using (var off = ExcelExportService.Build(rows, sheets, disc, SharedState.Settings, out var monitorOff))
            {
                var cells = Cells(off);
                check(cells.Count > 10 && SameCells(cells, Reference(false, disc, null, false)) && monitorOff.Warnings.All(w => !w.Contains("Inimfaktor")),
                    $"Excel: human_factor_in_monitor off → „Table p. 1” cells identical to MonitorSheetWriter without the human factor ({cells.Count} cells)");
                var summary = off.Worksheet("Kokkuvõte");
                var labels = Enumerable.Range(3, 60).Select(r => summary.Cell(r, 1).GetString()).Where(s => s.Length > 0).ToList();
                string SummaryValue(string label) => Enumerable.Range(3, 60).Where(r => summary.Cell(r, 1).GetString() == label).Select(r => summary.Cell(r, 2).GetString()).FirstOrDefault() ?? "";
                check(labels.Contains("Lõikeaeg kokku") && labels.Contains("Masinaaeg kokku") && labels.Contains("Inimfaktor kokku") && labels.Contains("Koguaeg kokku")
                      && labels.Contains("  Lehe peale panemine") && labels.Contains("  Detailide käsitsemine (sh abivahend)") && labels.Last() == "KOGUHIND"
                      && SummaryValue("Koguaeg kokku").StartsWith(JobTimeText.Min(nestJob.TotalMin)) && SummaryValue("Masinaaeg kokku").StartsWith(JobTimeText.Min(nestJob.MachineMin))
                      && SummaryValue("Lõikeaeg kokku") == "10,0 min",
                    $"Excel „Kokkuvõte”: machine time, activities (Jüri order) and total time {SummaryValue("Koguaeg kokku")} before KOGUHIND");
                var breakdown = off.Worksheet("Hinnajaotus");
                var headers = breakdown.Row(1).CellsUsed().Select(c => c.GetString()).ToList();
                double humanCell = breakdown.Cell(2, headers.IndexOf("Inimfaktor min/tk") + 1).GetDouble();
                double totalCell = breakdown.Cell(2, headers.IndexOf("Koguaeg min/tk") + 1).GetDouble();
                double cutCell = breakdown.Cell(2, headers.IndexOf("Lõikeaeg min") + 1).GetDouble();
                var nestShare = nestJob.PerPartShare("t2");
                check(headers.Contains("Inimfaktor min/tk") && headers.Contains("Koguaeg min/tk") && humanCell == Math.Round(nestShare.HumanMinPerPiece, 2)
                      && Math.Abs(totalCell - (cutCell + nestShare.MachineExtraMinPerPiece + nestShare.HumanMinPerPiece)) < 0.011 && headers.Count == 19,
                    $"Excel „Hinnajaotus”: columns „Inimfaktor min/tk” ({humanCell}) and „Koguaeg min/tk” ({totalCell}) from PerPartShare");
            }
            SharedState.Settings.HumanFactorInMonitor = true;
            using (var unconfirmedOn = ExcelExportService.Build(rows, sheets, disc, SharedState.Settings, out var monitorUnconfirmed))
                check(SameCells(Cells(unconfirmedOn), Reference(false, disc, null, false)) && monitorUnconfirmed.Warnings.Contains("Inimfaktor kinnitamata, Monitori ei lisatud"),
                    "Excel: switch on, weighted but unconfirmed → „Table p. 1” unchanged and the warning „Inimfaktor kinnitamata, Monitori ei lisatud”");
            var confirmedCfg = HumanFactorConfig.Defaults();
            confirmedCfg.UpdatedBy = "test";
            SharedState.HumanFactor = confirmedCfg;
            using (var confirmedOn = ExcelExportService.Build(rows, sheets, disc, SharedState.Settings, out var monitorConfirmed))
            {
                var cells = Cells(confirmedOn);
                var reference = Reference(false, disc, confirmedCfg, true);
                var plain = Reference(false, disc, null, false);
                var changed = cells.Where(kv => !plain.TryGetValue(kv.Key, out var p) || p != kv.Value).Select(kv => kv.Key).ToList();
                check(SameCells(cells, reference) && changed.Count > 0 && changed.All(a => a.StartsWith("C") || a.StartsWith("D"))
                      && monitorConfirmed.Warnings.Any(w => w.StartsWith("Inimfaktor lisatud Monitori aegadesse")),
                    $"Excel: switch on, confirmed weighted file → same as the new overload; only C/D cells of the machine rows change ({string.Join(",", changed)})");
            }
            SharedState.HumanFactor = null;
            var handlingMachine = new MachineConfig { Id = "disc", Name = "8kW Disc", SetupTimeMin = 0.3, HourlyRate = 120, HandlingSheetLoadMin = 2, HandlingSheetUnloadMin = 3, HandlingPerPartS = 45 };
            using (var legacyOn = ExcelExportService.Build(rows, sheets, handlingMachine, SharedState.Settings, out _))
                check(SameCells(Cells(legacyOn), Reference(true, handlingMachine, null, false)),
                    "Excel: switch on, HumanFactor = null, machine with handling times → exactly the old overload (2.7.15)");
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            SharedState.Settings.HumanFactorInMonitor = false;

            // ── Pakkumine: klient, 3 aega, mudel, lõppkontrolli värav ────────────────────────────────────────────────
            SharedState.SelectedClientName = "Näidisklient OÜ";
            SharedState.NestSheets = sheets;
            var quotePage = new QuoteHistoryPage(quoteRepo);
            ctx.Exercise(quotePage);
            var grid = (DataGrid)quotePage.FindName("QuotesGrid");
            var quoteHeaders = grid.Columns.Select(c => c.Header as string).ToList();
            // Veerud kuni „Koguaeg” (kaasa arvatud) peavad mahtuma 1366 px laiusel (tabel 1366 − 220 navigatsioon − 300 detail = 846 px,
            // püstkerimisriba 17 px) ilma horisontaalse kerimiseta; MinWidth ≥ päise tekst + 20 px polsterdus („Mudel” 56).
            double upToTotal = grid.Columns.Take(quoteHeaders.IndexOf("Koguaeg") + 1).Sum(c => c.MinWidth);
            check(quoteHeaders.Contains("Masinaaeg") && quoteHeaders.Contains("Inimfaktor") && quoteHeaders.Contains("Koguaeg") && quoteHeaders.Contains("Mudel") && quoteHeaders.Contains("Lõikeaeg")
                  && grid.Columns.All(c => c.MinWidth >= 56) && upToTotal <= 829 && quotePage.FindName("TxtDJobMin") is TextBlock && quotePage.FindName("TxtDModel") is TextBlock,
                $"quote history page: columns „Masinaaeg”, „Inimfaktor”, „Koguaeg”, „Mudel” and the detail rows exist; columns up to „Koguaeg” = {upToTotal} px ≤ 829 (visible at 1366 px)");
            var quote = (QuoteRecord)Invoke(quotePage, "BuildQuote", disc)!;
            var current = JobTimeService.Current()!;
            check(quote.ClientName == "Näidisklient OÜ" && quote.MachineId == "disc" && quote.TotalMin == 10.0 && quote.MachineMin == current.MachineMin
                  && quote.HumanMin == current.HumanMin && quote.JobMin == current.TotalMin && !current.SheetsEstimated
                  && quote.CutTimeModel == CutTimeProfile.ProfileOf(disc, SharedState.Settings) && quote.TimeBreakdown != null && quote.TimeBreakdown.HumanLines.Count == 10,
                $"quote: client from the selected customer, cutting time 10,0 stays TotalMin, machine/human/job minutes from JobTime (nest), model „{quote.CutTimeModel}”, breakdown JSON");
            check(quote.Rows.Count == SharedState.CalcRows.Count && quote.Rows.Zip(SharedState.CalcRows).All(p => QuotePart.Unpack(p.First.Part) is { } part
                    && part.PierceCount == p.Second.PierceCount && part.Outlines.Count == p.Second.Outlines.Count && part.OpsPrice == p.Second.OpsPrice),
                "quote: every row keeps its whole part (pierces, contours, operations), so opening it gives the same time and price");
            var triggers = new List<FinalCheckTrigger>();
            FinalCheckHooks.Gate = t => { triggers.Add(t); return false; };
            Invoke(quotePage, "BtnNewQuote_Click", null, new RoutedEventArgs());
            FinalCheckHooks.Gate = null;
            check(triggers.Count == 1 && triggers[0] == FinalCheckTrigger.QuoteSave, "quote: saving asks FinalCheckHooks.Ensure(QuoteSave) first; „Tagasi” cancels the save");

            // ── Tõlked ──────────────────────────────────────────────────────────────────────────────────────────────
            string[] texts = { "Masina aeg", "Koguaeg", "Aeg tüki kohta", "Puhas lõikeaeg", "Masina lisad/tk", "Inimfaktor/tk", "Koguaeg/tk", "Masinaaeg", "Koguaeg", "Mudel",
                "Lõikeaja mudel", "Inimfaktor min/tk", "Koguaeg min/tk", "hinnang, kinnitamata", "≈ hinnang, nestimata", "Läbilaskeaeg", "Masinaaeg kokku", "Koguaeg kokku",
                "Lehe tsükkel (paletivahetus, laadimine) + detailidevaheline aeg + seadistus / kogus, jagatud tüki kohta" };
            var untranslated = texts.Concat(jyri).Where(t => UiLanguage.Translate(t, "en") == t).ToList();
            check(untranslated.Count == 0 && UiLanguage.Translate("Koguaeg: 65,2 min", "en") == "Total time: 65,2 min",
                "translations: every new label, header and note has an English translation" + (untranslated.Count == 0 ? "" : " (missing: " + string.Join(", ", untranslated) + ")"));
            UiLanguage.Apply(calc, "en");
            bool english = lblMachine.Text == "Machine time" && lblTotal.Text == "Total time" && ((TextBlock)calc.FindName("LblPerPieceTime")).Text == "Time per piece";
            UiLanguage.Apply(calc, "et");
            check(english && lblMachine.Text == "Masina aeg" && lblTotal.Text == "Koguaeg", "calculation page in English: the cards and the per-piece block are translated and switch back");
            check(JobTimeText.Hint(nestJob, true).Contains("Machine cutting time:") && JobTimeText.Hint(nestJob, true).Contains("Part handling (incl. lifting aid):")
                  && JobTimeText.Groups(nestJob).Select(g => g.Label).SequenceEqual(jyri),
                "JobTimeText: Jüri's 7 members in order; English hint");
        }
        finally
        {
            FinalCheckHooks.Gate = savedGate;
            FinalCheckHooks.ManualOpen = savedManual;
            SharedState.CalcRows.Clear();
            foreach (var r in savedRows) SharedState.CalcRows.Add(r);
            SharedState.NestSheets = savedSheets;
            SharedState.Machines = savedMachines;
            SharedState.Materials = savedMaterials;
            SharedState.Settings = savedSettings;
            SharedState.HumanFactor = savedHumanFactor;
            SharedState.SelectedMachineId = savedMachineId;
            SharedState.SelectedClientName = savedClient;
            SharedState.SelectedMaterialGroup = savedGroup;
            SharedState.SelectedMaterialMark = savedMark;
            SharedState.SelectedThicknessMm = savedThickness;
        }
    }

    /// <summary>T2 nest: 3 lehte × 3 tk + 1 leht × 1 tk = 10 tk 1000×1000 lehel 3000×1500 (2 paigutust: RepeatCount 3 ja 1).</summary>
    private static List<NestSheet> T2Nest(CalcRowItem row)
    {
        NestSheet Sheet(int count, int repeat)
        {
            var sheet = new NestSheet { Width = 3000, Height = 1500, RepeatCount = repeat, SheetName = "3000×1500" };
            for (int i = 0; i < count; i++)
            {
                var part = row.ToPart();
                part.Quantity = 1;
                part.Outlines = new List<List<Point2D>> { new() { new(0, 0), new(1000, 0), new(1000, 1000), new(0, 1000) } };
                var placed = new PlacedPart { Part = part, X = 10 + i * 1005, Y = 10 };
                PartPlacement.Apply(placed, 0, false, false);
                sheet.PlacedParts.Add(placed);
            }
            return sheet;
        }
        return new List<NestSheet> { Sheet(3, 3), Sheet(1, 1) };
    }

    private static Dictionary<string, (string Type, string Format, string Value, bool Bold)> Cells(XLWorkbook wb)
        => wb.Worksheet(MonitorSheetWriter.SheetName).CellsUsed().ToDictionary(c => c.Address.ToString()!,
            c => (c.DataType.ToString(), c.Style.NumberFormat.Format, c.Value.ToString(CultureInfo.InvariantCulture), c.Style.Font.Bold));

    private static bool SameCells(Dictionary<string, (string, string, string, bool)> a, Dictionary<string, (string, string, string, bool)> b)
        => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var other) && other == kv.Value);

    private static object? Invoke(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(target, args);
}
