namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// CalcRowItem/Part.CutTimeStatus väärtused — Kalkulatsiooni leht kirjutab need reale ja Monitor-eksport
/// (MonitorSheetWriter) otsustab nende järgi hoiatused. Tühi = aeg arvutamata.
/// </summary>
public static class CutTimeStatuses
{
    /// <summary>BySofti kalibreering (CutTimeModel: masin × perekond × gaas × paksus).</summary>
    public const string Calibrated = "kalibreeritud";
    /// <summary>Tehnoloogiareegel, baastabel või lähim kiht väljaspool kalibreeritud paksusi — eksport hoiatab.</summary>
    public const string Uncalibrated = "kalibreerimata";
    /// <summary>TruTops LTT tabel (LttCutTimeModel) koos torkeajaga — Monitori jaoks kalibreeritud (TruTopsiga võrreldav).</summary>
    public const string Ltt = "LTT";
    /// <summary>LTT rida on, aga torkeaeg puudub (torge 0 s): aeg on liiga väike — eksport hoiatab torkeajast.</summary>
    public const string LttPierceMissing = "LTT, torge puudub";

    /// <summary>Kas eksporditav aeg on Monitori jaoks kalibreeritud: BySofti kalibreering või LTT aeg koos torkeajaga.</summary>
    public static bool IsCalibrated(string? status) => status is Calibrated or Ltt;
}
