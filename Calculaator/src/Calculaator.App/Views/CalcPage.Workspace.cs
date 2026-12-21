using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views
{
    /// <summary>2.7.31 tööala (Lehe kiri 26.10): tabel ei ole enam põhileht – impordiaken, detailide nimekiri ja päise eksport kasutavad seda
    /// lehte ka siis, kui see pole ekraanil. Siin on nende sisenemispunktid.</summary>
    public partial class CalcPage
    {
        /// <summary>Impordiakna / partii muutmise valik (masin, materjal, paksus, gaas – SharedState) lehe valikutesse ja ridadele: paksus
        /// kirjutatakse ridadele (materjali vahetus), hind arvutatakse ümber. Lõppkontrolli kinnitust ei puudutata.</summary>
        internal void ApplyImportSelection()
        {
            SyncCutGasComboFromState();
            PopulateMachineCombo();
            SyncMaterialCombosFromState();
            if (TryGetSelectedThickness(out var thickness)) ApplyThicknessToRows(thickness);
            RecalcAll();
            UpdateThicknessHint();
        }

        /// <summary>Komplektide arv detailide nimekirjast (sama loogika mis tabeli väljal).</summary>
        internal void ApplyKitFromWorkspace(int kit)
        {
            ApplyKitCount(kit);
            if (TxtSets != null && TxtSets.Text != kit.ToString()) TxtSets.Text = kit.ToString();
        }

        internal int KitCount => _prevKit;

        public enum TableThicknessResult { Same, Applied, Conflict }

        /// <summary>SourceMeta võti: koguste tabeli paksus erineb rea omast (kaust/silt) – rida punane, kuni operaator paksuse üle kontrollib (Jüri 27.10).</summary>
        internal const string ThicknessConflictKey = "thickness_conflict";

        /// <summary>Koguste tabelist tulnud paksus (Jüri 27.10). Kui real on juba oma paksus (kaustast või sildilt) ja see erineb, ei kirjutata üle: rida
        /// märgitakse konfliktiks (punane, tooltip „kaust 10 mm, tabel 5 mm”), et operaator kontrolliks. Paksuseta rida saab tabeli paksuse (allikas „käsitsi”).</summary>
        internal TableThicknessResult SetOwnThicknessFromTable(CalcRowItem row, double thicknessMm)
        {
            if (!(thicknessMm > 0)) return TableThicknessResult.Same;
            if (Math.Abs(row.Thickness - thicknessMm) < 1e-9) { ClearThicknessConflict(row); return TableThicknessResult.Same; }
            if (row.Thickness > 0 && FinalCheckInputBuilder.HasOwnThickness(row))
            {
                string origin = row.SourceMeta.TryGetValue(FinalCheckInputBuilder.OwnThicknessOriginKey, out var o) ? o?.ToString() ?? "" : "";
                string source = origin == FinalCheckInputBuilder.OwnThicknessFolder ? "kaust" : origin == FinalCheckInputBuilder.OwnThicknessLabel ? "silt" : "detail";
                string text = $"{source} {row.Thickness:0.##} mm, tabel {thicknessMm:0.##} mm";
                row.SourceMeta[ThicknessConflictKey] = text;
                var diagnostics = (row.SourceMeta.TryGetValue("import_diagnostics", out var d) ? d?.ToString() ?? "" : "")
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !l.Contains("THICKNESS_CONFLICT")).ToList();
                diagnostics.Insert(0, $"[Warning] THICKNESS_CONFLICT: paksus ei klapi – {text}; kontrolli, kumb on õige");
                row.SourceMeta["import_diagnostics"] = string.Join("\n", diagnostics);
                row.SourceMeta["import_status"] = "warning";
                row.NotifySourceMetaChanged();
                PartsGrid.Items.Refresh();
                return TableThicknessResult.Conflict;
            }
            row.Thickness = thicknessMm;
            OnRowThicknessEdited(row);
            row.Area = CalcBestArea(row);
            RecalcRow(row);
            PartsGrid.Items.Refresh();
            RefreshSummary();
            return TableThicknessResult.Applied;
        }

        /// <summary>Operaator kontrollis paksuse üle (muutis lahtris või tabel ja kaust klapivad): konflikti märge maha.</summary>
        internal static void ClearThicknessConflict(CalcRowItem row)
        {
            if (!row.SourceMeta.Remove(ThicknessConflictKey)) return;
            if (row.SourceMeta.TryGetValue("import_diagnostics", out var d))
            {
                var rest = (d?.ToString() ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !l.Contains("THICKNESS_CONFLICT")).ToList();
                if (rest.Count == 0) { row.SourceMeta.Remove("import_diagnostics"); row.SourceMeta.Remove("import_status"); }
                else { row.SourceMeta["import_diagnostics"] = string.Join("\n", rest); row.SourceMeta["import_status"] = rest.Any(l => l.Contains("[Warning]") || l.Contains("[Error]")) ? "warning" : "ok"; }
            }
            row.NotifySourceMetaChanged();
        }

        /// <summary>Kogus valitud ridadele (detailide nimekiri, mitme rea valik).</summary>
        internal void SetQuantity(IEnumerable<CalcRowItem> rows, int quantity)
        {
            if (quantity < 1) return;
            foreach (var row in rows.ToList())
            {
                if (row.Quantity == quantity) continue;
                row.Quantity = quantity;
                RecalcRow(row);
            }
            PartsGrid.Items.Refresh();
            RefreshSummary();
        }

        /// <summary>Lisatööd muutusid väljaspool tabelit (Alt+G, töökava): lisatööde hind ja rea koguhind.</summary>
        internal void AfterOperationsChanged(IEnumerable<CalcRowItem> rows)
        {
            foreach (var row in rows)
            {
                row.OpsPrice = row.Operations.Sum(o => o.UnitPrice * o.Quantity);
                row.TotalPrice = (row.UnitPrice + row.OpsPrice) * row.Quantity;
            }
            PartsGrid.Items.Refresh();
            RefreshSummary();
        }

        /// <summary>Failivaliku filter (DWG, DXF, BOX, STEP) praeguses keeles.</summary>
        internal static string ImportFileFilter => UiLanguage.Translate(StepTexts.PickFilter, SharedState.Settings?.Language);

        /// <summary>Päise menüü „Kalkulatsiooni Excel”.</summary>
        internal void ExportExcelFromWorkspace() => BtnExportExcel_Click(this, new RoutedEventArgs());

        /// <summary>2.7.32 (kiri p 2.1.3.2): true = nesting ei vasta praegustele andmetele, eksport peatub (sama kontroll ja teade mis
        /// nestingu ekspordil, <see cref="NestPage.StopForStaleNestExport"/>). Seab MainWindow.</summary>
        internal Func<Window?, bool>? StaleNestGuard { get; set; }

        private bool StopForStaleNest() => StaleNestGuard?.Invoke(Window.GetWindow(this) ?? HostWindow) == true;
    }
}
