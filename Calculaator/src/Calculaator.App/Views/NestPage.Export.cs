using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Media;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

// 2.7.16 lõppkontroll (D7, ptk 5.1): iga väljund (XLSX, PDF, DXF, XML) küsib enne kirjutamist väravalt FinalCheckGate.Ensure; aken avaneb
// ainult muutuse, vea või nesti muutuse korral. Kinnitatud sõrmejälje korral jäävad senised hüpikud (LTT katvus, osaline nest) ära.
public partial class NestPage
{
    /// <summary>Lehe enda aken (rakenduses peaaken); lehel ilma aknata (Ui.Smoke, Nesting.Quality) null → värav laseb aknata edasi.
    /// Peaakent varuks ei võeta: testis võib peaaken olla avatud, kuigi see leht ei ole selles.</summary>
    private Window? FinalCheckOwner => Window.GetWindow(this) ?? HostWindow;
    /// <summary>2.7.31: peaaken (MainWindow seab); testides null.</summary>
    internal Window? HostWindow { get; set; }

    private void BtnExportPdf_Click(object sender, RoutedEventArgs e)
    {
        // Kiri p 1.1: mitme partiiga töö – kõigi nestitud partiide lehed ühte PDF-i (NestPage.BatchesPdfDxf.cs).
        if (SharedState.HasMultipleBatches) { ExportPdfAllBatches(); return; }
        bool english = SharedState.Settings?.Language == "en";
        if (_isBusy || _sheets.Count == 0)
        {
            TxtStatus.Text = _isBusy
                ? (english ? "Wait for nesting to finish." : "Oota kuni nesting lõpetab arvutamise.")
                : (english ? "Calculate nesting before exporting a PDF." : "Arvuta enne PDF eksporti nesting.");
            SetStatusKind(StatusKind.Warn);
            return;
        }
        if (StopForTwinLineMachine()) return; // 2.7.29 kontroll: TwinLine paigutus masinale, mis TwinLine'i ei luba
        if (StopForMissingThickness(english ? "PDF export" : "PDF eksport")) return; // 2.7.30 (Jüri 21.10, vastus 21)
        if (StopForStaleNest()) return;      // 2.7.31: nesting arvutatakse muudatuse järel uuesti – vana paigutust ei ekspordita
        if (!FinalCheckGate.Ensure(FinalCheckOwner, FinalCheckTrigger.ExportPdf)) return;

        var optionsDialog = new PdfExportOptionsDialog { Owner = Window.GetWindow(this) };
        if (optionsDialog.ShowDialog() != true) return;
        var options = optionsDialog.Options;
        var dlg = new SaveFileDialog
        {
            Filter = english ? "PDF report (*.pdf)|*.pdf" : "PDF aruanne (*.pdf)|*.pdf",
            FileName = options.HasHiddenFields ? Path.ChangeExtension(DefaultNestingFileName("pdf"), null) + "_kliendile.pdf"
                                  : DefaultNestingFileName("pdf")
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var machineConfig = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
            var machine = machineConfig?.Name ?? "Määramata";
            // Masin läheb kaasa inimfaktori (käsitsemisajad) reaks kokkuvõttes – Seadete lüliti „Inimfaktor näidatakse PDF-is”.
            NestingPdfExportService.Export(dlg.FileName, _sheets, SharedState.SelectedClientName, machine,
                _layoutRules?.EffectiveGap ?? CurrentGap(),
                _layoutRules?.Margin ?? TryParseNumber(TxtMargin.Text, 10), options.HideCutTime, SharedState.Settings, options, machineConfig,
                twinLine: _layoutRules?.IsTwinLine ?? TwinLineOn,
                twinLineBeamMm: _layoutRules?.TwinLineBeamMm ?? TwinLineBeamFromSettings(),
                currentParts: SharedState.CalcRows.Select(row => row.ToPart()));
            string lttWarning = LttCoverageWarningSuffix(english);
            TxtStatus.Text = (english
                ? $"PDF exported: {Path.GetFileName(dlg.FileName)} ({_sheets.Count} layouts)."
                : $"PDF eksporditud: {Path.GetFileName(dlg.FileName)} ({_sheets.Count} paigutust).") + lttWarning;
            SetStatusKind(lttWarning.Length > 0 ? StatusKind.Warn : StatusKind.Ok);
            AppLogger.Log("Nesting", $"PDF export: {dlg.FileName}{lttWarning}");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = (english ? "PDF export failed: " : "PDF eksport ebaõnnestus: ") + ex.Message;
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "PDF export failed");
        }
    }

    private void BtnExportDxf_Click(object sender, RoutedEventArgs e)
    {
        // Kiri p 1.1: mitme partiiga töö – iga nestitud partii oma DXF-failiks (NestPage.BatchesPdfDxf.cs).
        if (SharedState.HasMultipleBatches) { ExportDxfAllBatches(); return; }
        bool english = SharedState.Settings?.Language == "en";
        if (_isBusy || _sheets.Count == 0)
        {
            TxtStatus.Text = _isBusy
                ? (english ? "Wait for nesting to finish." : "Oota kuni nesting lõpetab arvutamise.")
                : (english ? "Calculate nesting first." : "Arvuta enne nesting.");
            SetStatusKind(StatusKind.Warn);
            return;
        }
        if (StopForTwinLineMachine()) return; // 2.7.29 kontroll: TwinLine paigutus masinale, mis TwinLine'i ei luba
        if (StopForMissingThickness(english ? "DXF export" : "DXF eksport")) return; // 2.7.30 (Jüri 21.10, vastus 21)
        if (StopForStaleNest()) return;      // 2.7.31: vana paigutust ei ekspordita

        string client = SharedState.SelectedClientName.Trim();
        if (client.Length == 0)
        {
            MessageBox.Show(english ? "Select a customer before DXF export." : "Vali enne DXF eksporti klient.",
                english ? "DXF export" : "DXF eksport", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!FinalCheckGate.Ensure(FinalCheckOwner, FinalCheckTrigger.ExportDxf)) return;
        var materials = _sheets.SelectMany(s => s.PlacedParts)
            .Select(p => $"{p.Part.MaterialKey.Trim()} {p.Part.ThicknessMm:0.##} mm".Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string material = materials.Length == 0 ? "Materjal määramata" : string.Join(", ", materials);
        var dlg = new SaveFileDialog
        {
            Filter = english ? "DXF file (*.dxf)|*.dxf" : "DXF fail (*.dxf)|*.dxf",
            FileName = DefaultNestingFileName("dxf")
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            NestingDxfExportService.Export(dlg.FileName, _sheets, client, material, DateTime.Today);
            TxtStatus.Text = (english ? "DXF exported: " : "DXF eksporditud: ") + Path.GetFileName(dlg.FileName)
                + $" ({_sheets.Count} {(english ? "layouts" : "paigutust")})";
            SetStatusKind(StatusKind.Ok);
            AppLogger.Log("Nesting", $"DXF export: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = (english ? "DXF export failed: " : "DXF eksport ebaõnnestus: ") + ex.Message;
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "DXF export failed");
            MessageBox.Show(TxtStatus.Text, english ? "DXF export" : "DXF eksport",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnExportXml_Click(object sender, RoutedEventArgs e)
    {
        // 2.7.31: mitme partiiga töö – kõigi nestitud partiide lehed ühte faili (NestPage.Batches.cs).
        if (SharedState.HasMultipleBatches) { ExportXmlAllBatches(); return; }
        if (!TryEnsureExportReady(FinalCheckTrigger.ExportXml))
            return;

        var dlg = new SaveFileDialog
        {
            Filter = "XML fail (*.xml)|*.xml|Kõik failid (*.*)|*.*",
            FileName = DefaultNestingFileName("xml")
        };

        if (dlg.ShowDialog() != true)
            return;

        try
        {
            var path = NestingXmlExportService.Export(dlg.FileName, _sheets);
            string lttWarning = LttCoverageWarningSuffix();
            TxtStatus.Text = $"XML eksporditud: {Path.GetFileName(path)}{lttWarning}";
            SetStatusKind(lttWarning.Length > 0 ? StatusKind.Warn : StatusKind.Ok);
            AppLogger.Log("Nesting", $"XML export: {path}{lttWarning}");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = $"XML export ebaõnnestus: {ex.Message}";
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "XML export failed");
        }
    }

    /// <summary>Monitor-eksport (Table p. 1). Osalise nesti korral (nesti kogused erinevad Kalkulatsiooni ridadest)
    /// küsitakse enne faili valimist kinnitust ja olek ütleb OSALINE; kalibreerimata või puuduv lõikeaeg ja muud
    /// kirjutaja hoiatused jäävad olekusse nähtavale — eksport ei ole kunagi vaikne.</summary>
    private void BtnExportXlsx_Click(object sender, RoutedEventArgs e)
    {
        // 2.7.31 (kiri p 2.1.2.2): Monitori fail vajab klienti (veerg H).
        if (!ClientSelectedForExport(Window.GetWindow(this), "XLSX")) return;
        // 2.7.31: mitme partiiga töö – kõik nestitud partiid ühte Monitori faili (NestPage.Batches.cs).
        if (SharedState.HasMultipleBatches) { ExportXlsxAllBatches(); return; }
        if (!TryEnsureExportReady(FinalCheckTrigger.ExportXlsx))
            return;

        MonitorSheetJob job;
        try { job = NestingXlsxExportService.Prepare(_sheets); }
        catch (Exception ex)
        {
            TxtStatus.Text = $"XLSX ettevalmistus ebaõnnestus: {ex.Message}";
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "XLSX prepare failed");
            return;
        }
        // Osalise nesti küsimuse esitab lõppkontrolli aken (H10); kinnitatud sõrmejälje korral eraldi enam ei küsita.
        if (job.IsPartial && !FinalCheckGate.ConfirmedInWindow)
        {
            var answer = MessageBox.Show(
                job.PartialMessage + "\n\nKas ekspordid ikkagi nesti kogustega?",
                "Osaline nesting", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                TxtStatus.Text = "XLSX eksport katkestatud: nesting on OSALINE.";
                SetStatusKind(StatusKind.Warn);
                AppLogger.Log("Nesting", "XLSX export cancelled: partial nest. " + job.PartialMessage);
                return;
            }
        }
        if (!MonitorDataAccepted(new[] { job })) return;

        var dlg = new SaveFileDialog
        {
            Filter = "Excel fail (*.xlsx)|*.xlsx|Kõik failid (*.*)|*.*",
            FileName = DefaultNestingFileName("xlsx")
        };
        // 27.10: selle arvuti ekspordi kaust (Seaded) → salvestatakse küsimata; muidu dialoog nagu enne.
        var target = MonitorExportSaver.Choose(dlg, MonitorAutoFileName());
        if (target == null)
            return;

        try
        {
            var saved = MonitorExportSaver.Write(target, path => NestingXlsxExportService.Export(path, job));
            var result = saved.Result;
            // Kirjutaja hoiatused + LTT grupiga masinal detailid, mille aeg ei ole LTT-st (ka siis, kui tabel on importimata);
            // torke puudumisest hoiatab kirjutaja ise, siis sama lauset teist korda ei lisata.
            string warnings = (result.Warnings.Count + result.ScrapNotes.Count > 0 ? " · " + string.Join(" · ", result.Warnings.Concat(result.ScrapNotes)) : string.Empty)
                + LttCoverageWarningSuffix(includePierceMissing: !CalcPage.WriterWarnsPierceMissing(result.Warnings))
                + TimeCorrectionWarningSuffix();
            TxtStatus.Text = (result.IsPartial ? "OSALINE · " : string.Empty)
                + $"XLSX eksporditud: {saved.Path} ({result.SheetRowCount} lehte, {result.PartCount} detaili)" + warnings + MonitorExportSaver.Note(saved);
            ShowMonitorSaveStatus(warnings.Length > 0, saved);
            AppLogger.Log("Nesting", $"XLSX export: {saved.Path}{warnings}");
            OfferConsumeStockRemnants(_sheets);   // Jüri 10.11 (jäägiladu): kasutatud laojäägid kasutatuks
        }
        catch (Exception ex)
        {
            TxtStatus.Text = $"XLSX export ebaõnnestus: {ex.Message}";
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "XLSX export failed");
        }
    }

    /// <summary>Ekspordi eeldused: nesting valmis, lõppkontrolli värav (<paramref name="trigger"/>: XLSX või XML) lubab jätkata ja LTT
    /// katvuse küsimus (ainult masinal, mille järjekorras on LTT esimene; kinnitatud sõrmejälje korral kattis selle aken).</summary>
    private bool TryEnsureExportReady(FinalCheckTrigger trigger)
    {
        if (_isBusy)
        {
            TxtStatus.Text = "Oota kuni nesting lõpetab arvutamise.";
            SetStatusKind(StatusKind.Warn);
            return false;
        }

        if (_sheets == null || _sheets.Count == 0)
        {
            TxtStatus.Text = "Ekspordi jaoks arvuta enne nesting.";
            SetStatusKind(StatusKind.Warn);
            return false;
        }

        // 2.7.29 kontroll: TwinLine paigutus masinale, mis TwinLine'i ei luba (masin vahetati pärast arvutust), ei lähe XML-i ega XLSX-i.
        if (StopForTwinLineMachine()) return false;

        // 2.7.28: paksuseta rida (programm ei vali paksust ise) peatab ekspordi selge teatega; ei toetu lõppkontrollile, sest seade
        // „SkipFinalCheckPrompt” lülitab selle välja.
        if (StopForMissingThickness(trigger switch
            {
                FinalCheckTrigger.ExportXml => "XML eksport",
                FinalCheckTrigger.ExportPdf => "PDF eksport",
                FinalCheckTrigger.ExportDxf => "DXF eksport",
                _ => "XLSX eksport",
            })) return false;

        // 2.7.31 (kiri p 2.1.3.2): pärast muudatust arvutatakse nesting ise uuesti; vana paigutust ei ekspordita (täpsemad põhjused enne).
        if (StopForStaleNest()) return false;

        var selectedMachine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
        if (selectedMachine != null && _sheets.Any(sheet => !FinestSteelCalculator.Core.Services.MachineSheetPolicy.Fits(selectedMachine, sheet.Width, sheet.Height)))
        {
            var bed = FinestSteelCalculator.Core.Services.MachineSheetPolicy.Bed(selectedMachine);
            TxtStatus.Text = $"Eksport peatatud: mõni leht ületab masina „{selectedMachine.Name}” tööala {bed.Width:0} × {bed.Height:0} mm. Arvuta paigutus sobivate lehtedega uuesti.";
            SetStatusKind(StatusKind.Error);
            return false;
        }

        // 2.7.16 lõppkontroll (ptk 5.1): väljund avab akna ainult muutuse, vea või nesti muutuse korral; „Tagasi” jätab eksportimata.
        if (!FinalCheckGate.Ensure(FinalCheckOwner, trigger))
        {
            TxtStatus.Text = "Eksport katkestatud: lõppkontroll.";
            SetStatusKind(StatusKind.Warn);
            return false;
        }
        if (FinalCheckGate.ConfirmedForCurrentInput) return true; // aken kattis LTT katvuse (H5) küsimuse
        if (!AsksLttCoverage(trigger)) return true;               // kiri p 1.1: PDF/DXF (mitu partiid) – LTT-d ei küsita nagu ühe partiiga

        if (SharedState.CuttingParameters == null) return true; // LTT has not yet been installed.

        // LTT grupiga seotud masin: hoiata nestitud detailidest, mille aeg ei tule LTT tabelist (Monitor saab
        // TruTopsiga võrreldava aja ainult LTT-st). Kalkulatsiooni read leitakse detaili id järgi.
        var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
        var nestedIds = _sheets.SelectMany(s => s.PlacedParts).Select(p => p.Part.Id).ToHashSet();
        var rows = SharedState.CalcRows.Where(r => nestedIds.Contains(r.Id)).ToList();
        if (!CalcPage.ConfirmLttCoverage(machine, rows.Count > 0 ? rows : SharedState.CalcRows))
        {
            TxtStatus.Text = "Eksport katkestatud: lõikeaeg ei ole LTT tabelist.";
            SetStatusKind(StatusKind.Warn);
            return false;
        }

        return true;
    }

    /// <summary>LTT katvust küsitakse Monitori failide (XLSX, XML) ekspordil; PDF ja DXF ei küsi (ka ühe partiiga mitte).</summary>
    private static bool AsksLttCoverage(FinalCheckTrigger trigger) => trigger is not (FinalCheckTrigger.ExportPdf or FinalCheckTrigger.ExportDxf);

    /// <summary>LTT grupiga masinal: nestitud detailid (olek Kalkulatsiooni realt id järgi, rea puudumisel nesti koopialt),
    /// mille lõikeaeg ei tule LTT tabelist, ja eraldi LTT ajaga detailid ilma torkeajata — mitteblokeeriv " · hoiatus"
    /// ekspordi olekusse; tühi, kui hoiatust pole.</summary>
    private string LttCoverageWarningSuffix(bool english = false, bool includePierceMissing = true)
    {
        var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
        // 2.7.16: ainult masinal, mille järjekorras on LTT esimene (Star 12 ja Fiiber ei nurise); staatiline LttCoverageWarning ei muutu.
        if (!CalcPage.IsLttFirst(machine, SharedState.Settings)) return string.Empty;
        var statuses = _sheets.SelectMany(s => s.PlacedParts).Select(p => p.Part).GroupBy(p => p.Id)
            .Select(g => SharedState.CalcRows.FirstOrDefault(r => r.Id == g.Key)?.CutTimeStatus ?? g.First().CutTimeStatus);
        var warning = CalcPage.LttCoverageWarning(machine, statuses, english, includePierceMissing);
        return warning == null ? string.Empty : " · " + warning;
    }

    /// <summary>Monitori xlsx: valitud masina LTT aeg on korrigeeritud (ltt_time_correction_pct ≠ 100 või aktiivsusfaktor
    /// skaleerib aega) → oranž märge olekusse, sest veerud C/D ei võrdu TruTopsiga. Tühi, kui aeg on TruTopsi oma.</summary>
    private static string TimeCorrectionWarningSuffix(bool english = false)
    {
        var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
        var warning = PricingService.TimeCorrectionWarning(machine, SharedState.Settings, english);
        return warning == null ? string.Empty : " · " + warning;
    }

    private static string DefaultNestingFileName(string extension)
    {
        var client = SharedState.SelectedClientName.Trim();
        var safe = new string(client.Select(c => Path.GetInvalidFileNameChars().Contains(c) || char.IsControl(c) ? '_' : c).ToArray());
        safe = safe.Trim(' ', '.', '_');
        return $"nesting_{DateTime.Now:yyyyMMdd_HHmmss}" +
            (safe.Length > 0 ? $"_{safe}" : "") + $".{extension}";
    }

    /// <summary>27.10: Monitori XLSX küsimata salvestuse nimi <c>&lt;Klient&gt;_&lt;yyyy-MM-dd_HHmm&gt;.xlsx</c>; kliendita senine vaikenimi.</summary>
    private static string MonitorAutoFileName()
        => ExportFileNames.AutoName(SharedState.SelectedClientName, DateTime.Now, null, "xlsx") ?? DefaultNestingFileName("xlsx");

    /// <summary>27.10: Monitori XLSX salvestuse olek. Ok-teate paneel on muidu peidus; küsimata salvestuse (kuhu fail läks), kättesaamatu kausta
    /// ja ühekordse vihje korral peab teade nähtav olema – paneel ja vahekaart „Tulemus” avatakse.</summary>
    private void ShowMonitorSaveStatus<T>(bool warnings, MonitorExportSaver.Saved<T> saved)
    {
        SetStatusKind(warnings || saved.MissingFolder != null ? StatusKind.Warn : StatusKind.Ok);
        if (_statusKind is StatusKind.Warn || !(saved.Automatic || saved.ShowFolderHint)) return;
        NestStatusPanel.Visibility = Visibility.Visible;
        if (RightTabs != null && TabUsage != null && !Equals(RightTabs.SelectedItem, TabUsage)) RightTabs.SelectedItem = TabUsage;
    }

    /// <summary>2.7.30 (Jüri 21.10, vastus 21): XLSX, XML, PDF ja DXF eksport kontrollivad paksust ühtemoodi. Kui mõnel Kalkulatsiooni real või paigutatud
    /// detailil paksus puudub, ei lähe pooleli osa lõplikku tootmisfaili: olekureal ja veateates on puuduvate detailide nimed, Kalkulatsiooni tabelis on
    /// need read punased (<see cref="Models.CalcRowItem.ThicknessMissing"/>). Ei toetu lõppkontrollile, sest seade „SkipFinalCheckPrompt” lülitab selle välja.
    /// Veateade avaneb ainult aknas oleval lehel (testis aknata lehel jääb olekurida).</summary>
    private bool StopForMissingThickness(string caption)
    {
        var names = MissingThicknessPartNames(_sheets);
        if (names.Count == 0) return false;
        string message = MissingThicknessExportMessage(names);
        TxtStatus.Text = message;
        SetStatusKind(StatusKind.Error);
        if (FinalCheckOwner is { } owner)
            MessageBox.Show(owner, message, caption, MessageBoxButton.OK, MessageBoxImage.Error);
        return true;
    }

    /// <summary>Paksuseta detailide nimed: Kalkulatsiooni read (nimeta rida = „rida N”) ja paigutatud detailid, mille paksus pole positiivne arv.</summary>
    internal static List<string> MissingThicknessPartNames(IEnumerable<NestSheet> sheets)
    {
        var rows = SharedState.CalcRows.Select((r, i) => (Row: r, Index: i))
            .Where(x => !(x.Row.Thickness > 0) || !double.IsFinite(x.Row.Thickness))
            .Select(x => string.IsNullOrWhiteSpace(x.Row.Name) ? L($"rida {x.Index + 1}", $"row {x.Index + 1}") : x.Row.Name.Trim());
        var placed = sheets.SelectMany(s => s.PlacedParts).Where(p => !(p.Part.ThicknessMm > 0) || !double.IsFinite(p.Part.ThicknessMm))
            .Select(p => p.Part.Name?.Trim() ?? "").Where(n => n.Length > 0);
        return rows.Concat(placed).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ekspordi peatamise teade: üldine paksuseteade ja kuni 10 detaili nime.</summary>
    internal static string MissingThicknessExportMessage(IReadOnlyList<string> names)
    {
        string list = string.Join(", ", names.Take(10)) + (names.Count > 10 ? $" (+{names.Count - 10})" : "");
        return RowsWithoutThicknessMessage() + " " + L($"Eksport peatatud, paksus puudub: {list}.", $"Export stopped, no thickness: {list}.");
    }
}
