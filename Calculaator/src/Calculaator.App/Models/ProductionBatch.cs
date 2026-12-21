using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Models;

/// <summary>
/// 2.7.31 (partiid, Jüri 26.10): üks partii töös – oma masin (pink), materjal, mark, paksus, read ja nesting. Kalkulatsiooni ja Nestingu
/// leht näitavad aktiivset partiid (selle andmed elavad siis <see cref="SharedState.CalcRows"/>, <see cref="SharedState.NestSheets"/> ja
/// <c>SharedState.Selected*</c> väljadel); partii vahetus (MainWindow.Batches.cs) salvestab aktiivse partii <see cref="Snapshot"/>-isse ja
/// taastab teise sama teed pidi, mida kasutab projekti avamine. Monitori Excel ja nestingu XML/XLSX koondavad kõik partiid.
/// </summary>
public sealed class ProductionBatch
{
    /// <summary>Valikud, read ja nestingu olek projektifaili kujul (klient on terve töö oma, partiis seda ei kasutata). Aktiivse partii
    /// puhul aegunud, kuni see vahetuse või salvestuse ajal uuesti jäädvustatakse.</summary>
    public ProjectFile Snapshot { get; set; } = new();

    /// <summary>Selle seansi elavad read (arvutatud hind, lõikeaeg ja selle olek, kaal). null = partii on avatud ainult failist ega ole
    /// veel ekraanil olnud – koondeksport näitab selle enne korra ära, et väärtused oleksid praeguste seadetega arvutatud.</summary>
    public List<CalcRowItem>? LiveRows { get; set; }

    /// <summary>Selle seansi nestingu lehed (koondekspordiks); null koos <see cref="LiveRows"/>-iga.</summary>
    public IReadOnlyList<NestSheet>? LiveSheets { get; set; }

    /// <summary>Masin ja paksus, millega partii nesting arvutati (H11 lõppkontroll: „nestiti masinal A, nüüd valitud B”); null = nestingut pole
    /// või see tuli failist (siis kehtib projekti avamise reegel: faili masin ja paksus).</summary>
    public string? NestMachineId { get; set; }
    public double? NestThicknessMm { get; set; }
}

/// <summary>Ühe partii andmed koondekspordiks (Monitori Excel, nestingu XML/XLSX).</summary>
public sealed record BatchExportData(int Number, string Label, MachineConfig? Machine, string CutGas,
    IReadOnlyList<CalcRowItem> Rows, IReadOnlyList<NestSheet> Sheets, bool IsActive, bool TwinLineLayout = false);
