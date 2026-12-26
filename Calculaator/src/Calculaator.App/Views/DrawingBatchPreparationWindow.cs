using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>How a row of the batch cleaner is shown: green = the analysis is consistent and waits for the operator's confirmation,
/// yellow = look twice, red = the operator has to enter or fix something, blue = the drawing has several similar views and the operator chooses
/// between them (the file is listed separately and is not used until the choice is made).</summary>
/// <summary>Colour of the result cell. <see cref="Attention"/> (orange, 2.7.31, Jüri 21.10, vastused 15–18): the program went on where it used to stop or stay green - 3D objects left out,
/// no paper frame, proxy objects or tables skipped, a unit proposed for a unitless file - and the operator looks at the contours before confirming. Green means no problem was found.</summary>
public enum BatchRowLevel { Neutral, Ok, Warn, Error, Choose, Attention }

public sealed class BatchDrawingRow : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private void Raise(params string[] names) { foreach (var name in names) PropertyChanged?.Invoke(this, new(name)); }

    public string FilePath { get; set; } = "";
    public string Name => Path.GetFileName(FilePath);
    private string status = DwgTexts.T(DwgTexts.RowPending, DwgTexts.Language);
    public string Status { get => status; set { if (status == value) return; status = value; Raise(nameof(Status)); } }
    private BatchRowLevel level;
    /// <summary>Colour of the result cell.</summary>
    public BatchRowLevel Level { get => level; set { if (level == value) return; level = value; Raise(nameof(Level), nameof(LevelSymbol)); } }
    public string LevelSymbol => level switch { BatchRowLevel.Ok => "✔", BatchRowLevel.Warn => "⚠", BatchRowLevel.Error => "✖", BatchRowLevel.Choose => "⇄", BatchRowLevel.Attention => "!", _ => "" };
    private string detail = "";
    /// <summary>The full text of the result (tooltip): every warning of the analysis.</summary>
    public string Detail { get => detail; set { if (detail == value) return; detail = value; Raise(nameof(Detail)); } }

    private double sourceWidth, sourceHeight, realWidth;
    private bool reviewed, scaleEdited;
    /// <summary>Width and height of the selected contours as drawn (drawing units).</summary>
    public double SourceWidth { get => sourceWidth; set { if (sourceWidth.Equals(value)) return; sourceWidth = value; Raise(nameof(SourceWidth), nameof(SourceWidthText), nameof(Scale), nameof(ScaleText), nameof(SizeText)); } }
    public double SourceHeight { get => sourceHeight; set { if (sourceHeight.Equals(value)) return; sourceHeight = value; Raise(nameof(SizeText)); } }
    /// <summary>Real width in mm. The operator's edit cancels the confirmation and makes the scale the operator's own decision.</summary>
    public double RealWidth { get => realWidth; set => SetRealWidth(value, byOperator: true); }
    /// <summary>Real size ÷ drawn size (6 = a drawing at 1:6); 0 while the real width is empty. The other face of <see cref="RealWidth"/>.</summary>
    public double Scale { get => sourceWidth > 0 && realWidth > 0 ? realWidth / sourceWidth : 0; set => RealWidth = sourceWidth > 0 && double.IsFinite(value) && value > 0 ? sourceWidth * value : 0; }
    public bool Reviewed
    {
        get => reviewed;
        set
        {
            // A drawing with several similar views is used only after the operator has chosen one: ticking the file does not stand in for the choice.
            if (value && NeedsViewChoice)
            {
                Raise(nameof(Reviewed));
                Rejected?.Invoke(this, DwgTexts.Fmt(DwgTexts.RowTickRejected, DwgTexts.Language, Name));
                return;
            }
            // 2.7.29: a drawing whose selected contours cannot be made into parts is used only after the operator has chosen the contours in the single cleaner.
            if (value && NeedsContourChoice)
            {
                Raise(nameof(Reviewed));
                Rejected?.Invoke(this, DwgTexts.Fmt(DwgTexts.RowTickRejectedContours, DwgTexts.Language, Name, contourProblem));
                return;
            }
            if (reviewed == value) return;
            reviewed = value; Raise(nameof(Reviewed));
        }
    }
    /// <summary>The row refused a change (a tick on a file that still needs its view chosen): the window says why on its status line.</summary>
    public event Action<BatchDrawingRow, string>? Rejected;
    private PreparedDrawing? drawing;
    private List<Part>? manualParts;
    public PreparedDrawing? Drawing { get => drawing; set { drawing = value; Raise(nameof(NeedsViewChoice), nameof(NeedsContourChoice), nameof(ContourProblem), nameof(SelectionGuessed), nameof(SizeText), nameof(ViewChoiceSummary), nameof(SourceWidthText), nameof(ScaleText), nameof(RealWidthText)); } }
    public List<Part>? ManualParts { get => manualParts; set { manualParts = value; Raise(nameof(NeedsViewChoice), nameof(NeedsContourChoice), nameof(ContourProblem), nameof(SelectionGuessed), nameof(SizeText), nameof(ViewChoiceSummary), nameof(SourceWidthText), nameof(ScaleText), nameof(RealWidthText)); } }
    /// <summary>The drawing has several similar views and nobody has chosen between them (neither the picker nor the single cleaner): the file is listed
    /// separately, "Märgi kõik kasutatavad" leaves it alone and it cannot be confirmed.</summary>
    public bool NeedsViewChoice => manualParts == null && drawing is { ViewChoiceOpen: true };
    private string contourProblem = "";
    /// <summary>Why the contours the program selected cannot be made into parts (they cross each other or are too complex); empty when they can. The row is yellow, is not ticked
    /// by "Märgi kõik kasutatavad" and cannot be confirmed here: the operator opens the file in the single cleaner and chooses the contours (2.7.29; until 2.7.28 such a file
    /// turned the row red with the error text and the operator had no way forward in the table).</summary>
    public string ContourProblem => manualParts == null ? contourProblem : "";
    public bool NeedsContourChoice => ContourProblem.Length > 0;
    /// <summary>The program had to guess which contour is the part (no paper frame, the contours of the whole drawing did not fit together): the operator ticks such a row on purpose.</summary>
    public bool SelectionGuessed => manualParts == null && drawing != null && drawing.Stats.ContainsKey("selection_guess") && !drawing.ViewChosenByOperator;
    /// <summary>One line for the list of files that need a view choice: the file and the sizes of its candidates, in the reading order of the sheet.</summary>
    public string ViewChoiceSummary => drawing == null || drawing.ViewCandidates.Count < 2 ? Name
        : $"{Name} · {drawing.ViewCandidates.Count} " + Tr("sarnast vaadet") + ": " + string.Join(" · ", drawing.ViewCandidates.Select(v => v.SizeText)) + " mm";
    private static string Tr(string text) => DwgTexts.T(text, DwgTexts.Language);
    private DwgScaleState? scaleState;
    /// <summary>What the analysis found about the scale; null for sources the dimension analysis does not cover.</summary>
    public DwgScaleState? ScaleState { get => scaleState; private set { scaleState = value; Raise(nameof(ScaleBlocked)); } }
    /// <summary>Scale unknown or contradictory and the operator has not entered one: "Märgi kõik kasutatavad" leaves the row alone.</summary>
    public bool ScaleBlocked => !scaleEdited && scaleState is DwgScaleState.Conflict or DwgScaleState.Unknown;
    /// <summary>The suggestion stands on weak ground (few or disagreeing dimensions, a mass that does not fit, no dimension at all so that ×1 is only
    /// assumed from the file's unit): the operator ticks such a row on purpose, "Märgi kõik kasutatavad" does not do it for them. These are the yellow
    /// rows. (Until the review of 2.7.27 a millimetre drawing without dimensions was yellow and still ticked by "Märgi kõik kasutatavad".) Several
    /// similar views are not a yellow row any more: the file needs the operator's choice (<see cref="NeedsViewChoice"/>).</summary>
    public bool NeedsLook => Drawing != null && (blockLook && manualParts == null || !scaleEdited && scaleState is DwgScaleState.Check or DwgScaleState.Assumed && !plainDrawing);
    /// <summary>2.7.34: plokkidest võetud detail, mille seest jäi jooni välja või mille välismõõtu joonise mõõtude seas ei ole.</summary>
    private bool blockLook;
    /// <summary>The only reason for a look is <see cref="blockLook"/>: the contours are the ones the drawing names, so the review window is not opened by itself - the operator reads the row and ticks it.</summary>
    public bool OnlyBlockLook => blockLook && (scaleEdited || !(scaleState is DwgScaleState.Check or DwgScaleState.Assumed && !plainDrawing));
    /// <summary>2.7.34: the drawing holds nothing but the parts (<see cref="DrawingGeometryConfidence.IsPlainPartDrawing"/>): a scale ×1 taken from the unit of the file, or said by its few dimensions, needs no look (<see cref="DrawingGeometryConfidence.ScaleSettled"/>).</summary>
    private bool plainDrawing;

    private bool geometryAttention;
    private string unit = "";
    /// <summary>The units the operator can choose for a unitless drawing (2.7.31) and their factor to millimetres.</summary>
    public static readonly IReadOnlyList<string> Units = new[] { "mm", "cm", "m", "in" };
    private static double UnitFactor(string name) => name switch { "cm" => 10, "m" => 1000, "in" => 25.4, _ => 1 };
    /// <summary>The file has no unit and no dimensions and the program proposed millimetres (2.7.31, Jüri 21.10, vastus 15): the row is orange until the operator confirms or changes the unit
    /// (the unit column, a typed scale or real width, or the single cleaner).</summary>
    public bool UnitProposed => manualParts == null && !scaleEdited && drawing?.Scale is { UnitProposed: true };
    /// <summary>The unit column can be used: the drawing is unitless and has no dimensions (the proposal is open, or the operator chose a unit already).</summary>
    public bool UnitSelectable => manualParts == null && drawing?.Scale is { UnitProposed: true } && !NeedsViewChoice;
    /// <summary>The cell of the unit column: "mm" while proposed, the operator's choice after it; empty on a row whose unit is not in question. Choosing a unit sets the scale
    /// (mm ×1, cm ×10, m ×1000, in ×25.4) as the operator's decision.</summary>
    public string UnitText
    {
        get => !UnitSelectable ? "" : unit.Length > 0 ? unit : "mm";
        set
        {
            if (!UnitSelectable || value is null || !Units.Contains(value)) { Raise(nameof(UnitText)); return; }
            unit = value;
            SetRealWidth(sourceWidth * UnitFactor(value), byOperator: true, force: true);
            Raise(nameof(UnitText), nameof(UnitProposed));
        }
    }
    /// <summary>Something about the geometry asks for a look before the row is used (3D objects left out, no paper frame, proxy objects or tables skipped): the row stays orange
    /// after the operator's scale, only the single cleaner's confirmation settles it.</summary>
    public bool GeometryAttention => manualParts == null && geometryAttention;

    private string analysedStatus = "", analysedDetail = "";

    private void SetRealWidth(double value, bool byOperator, bool force = false)
    {
        if (realWidth.Equals(value) && !force) return;
        realWidth = value;
        if (byOperator) { Reviewed = false; scaleEdited = true; Raise(nameof(ScaleBlocked), nameof(UnitProposed)); }
        Raise(nameof(RealWidth), nameof(RealWidthText), nameof(Scale), nameof(ScaleText), nameof(SizeText));
        if (byOperator && analysedStatus.Length > 0)
        {
            // The sentence of the analysis described the number the program suggested: after the operator's own decision it says so instead of
            // staying on the row as if it still described the row.
            string language = DwgTexts.Language;
            string mine = realWidth > 0
                ? NeedsViewChoice
                    ? DwgTexts.Fmt(DwgTexts.ScaleManualOpen, language, Scale.ToString("0.####", CultureInfo.InvariantCulture))
                    : DwgTexts.Fmt(DwgTexts.ScaleManual, language, Scale.ToString("0.####", CultureInfo.InvariantCulture), SizeTextIn(language))
                : DwgTexts.T(DwgTexts.ScaleCleared, language);
            Status = DwgTexts.Fmt(DwgTexts.ManualThenAnalysis, language, mine, analysedStatus); Detail = mine + Environment.NewLine + analysedDetail;
            // a typed scale does not settle the view between several similar ones: the row stays blue until the view is chosen
            var basic = NeedsContourChoice || SelectionGuessed ? BatchRowLevel.Warn : realWidth > 0 ? BatchRowLevel.Ok : BatchRowLevel.Error;
            Level = NeedsViewChoice ? BatchRowLevel.Choose : GeometryAttention && basic != BatchRowLevel.Error ? BatchRowLevel.Attention : basic;
        }
    }

    private static string Format(double value, string format) => value > 0 && double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "";
    private static double ParseNumber(string? text, string what)
    {
        string t = (text ?? "").Trim().TrimStart('×', 'x', 'X').Trim();
        if (t.Length == 0) return 0;
        if (!NumberInput.TryParse(t, out double value, "mm") || value < 0)
        {
            string language = DwgTexts.Language;
            throw new ArgumentException(DwgTexts.Fmt(DwgTexts.NumberInvalid, language, DwgTexts.T(what, language), text));
        }
        return value;
    }

    /// <summary>The cell text of the real width (typed numbers are read the same on every Windows locale, "12,5" = "12.5"). Empty while the row waits for the
    /// choice of a view: the number would be the program's guess for a view nobody has chosen (the same goes for <see cref="ScaleText"/> and <see cref="SourceWidthText"/>).</summary>
    public string RealWidthText { get => NeedsViewChoice ? "" : Format(realWidth, "0.###"); set => RealWidth = ParseNumber(value, DwgTexts.WhatRealWidth); }
    public string ScaleText { get => NeedsViewChoice ? "" : Format(Scale, "0.####"); set => Scale = ParseNumber(value, DwgTexts.WhatScale); }
    /// <summary>The scale in a sentence of the log or the status line: "mõõtkava ×6", or "mõõtkava teadmata" while the row has none (the chosen view has no measured
    /// dimensions: real width 0, <see cref="ScaleText"/> empty) - never the empty "mõõtkava ×,".</summary>
    public string ScaleWords => ScaleWordsIn(DwgTexts.Language);

    /// <summary><see cref="ScaleWords"/> in the language given (the log of the cleaner is Estonian whatever the language of the interface).</summary>
    public string ScaleWordsIn(string? language) => ScaleText.Length > 0 ? DwgTexts.Fmt(DwgTexts.ScaleWordsKnown, language, ScaleText) : DwgTexts.T(DwgTexts.ScaleWordsUnknown, language);
    /// <summary>The cell text of the drawn width of the selected contours (drawing units); empty without a selection and while a view choice is open.</summary>
    public string SourceWidthText => NeedsViewChoice ? "" : Format(sourceWidth, "0.###");
    /// <summary>The real size of the selection, "1000 × 400": width and height times the scale.</summary>
    public string SizeText => SizeTextIn(DwgTexts.Language);

    /// <summary><see cref="SizeText"/> in the language given (the log of the cleaner is Estonian whatever the language of the interface).</summary>
    public string SizeTextIn(string? language)
    {
        // The size of a drawing whose view is not chosen yet would be the program's guess: the cell asks for the choice instead.
        if (NeedsViewChoice) return DwgTexts.T(DwgTexts.SizeChooseView, language);
        if (sourceWidth <= 0 || sourceHeight <= 0) return "";
        double scale = Scale;
        return scale > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{sourceWidth * scale:0.#} × {sourceHeight * scale:0.#}")
            : DwgTexts.Fmt(DwgTexts.SizeDrawnUnknown, language, sourceWidth.ToString("0.#", CultureInfo.InvariantCulture), sourceHeight.ToString("0.#", CultureInfo.InvariantCulture));
    }

    /// <summary>Everything a finished analysis says about the row, worked out away from the window's thread.</summary>
    public sealed record Analysis(PreparedDrawing Drawing, double SourceWidth, double SourceHeight, double RealWidth, DwgScaleState? ScaleState,
        string Status, string Detail, BatchRowLevel Level, string ContourProblem = "", bool GeometryAttention = false, bool Plain = false, bool Look = false);

    /// <summary>Takes the selected contours of the analysis, the scale decision and the warnings into one row: what is drawn, what the
    /// scale is, what it means for the real size and what the operator must look at. A selection that cannot be made into parts does not throw (2.7.29): the analysis then carries
    /// <see cref="Analysis.ContourProblem"/> and a yellow row that asks the operator to choose the contours.</summary>
    /// <param name="language">The language of the texts of the row (<see cref="DwgTexts"/>); null = the language of the interface.</param>
    public static Analysis Compute(PreparedDrawing drawing, string? language = null)
    {
        language ??= DwgTexts.Language;
        var selected = drawing.Contours.Where(c => c.Selected).ToList();
        var points = selected.SelectMany(c => c.Points).ToList();
        double width = points.Count > 0 ? points.Max(p => p.X) - points.Min(p => p.X) : 0, height = points.Count > 0 ? points.Max(p => p.Y) - points.Min(p => p.Y) : 0;
        var decision = drawing.Scale;
        bool plain = DrawingGeometryConfidence.IsPlainPartDrawing(drawing), settled = DrawingGeometryConfidence.ScaleSettled(drawing);
        double real; string scaleSentence; BatchRowLevel level;
        if (decision != null)
        {
            real = decision.FillsRealSize ? width * decision.EffectiveScale : 0;
            scaleSentence = decision.Message;
            // 2.7.34: puhas detailijoonis (ainult detailid, midagi ei jäetud kõrvale), mille mõõtkava ×1 tuleb faili ühikust, on roheline nagu otse loetud DXF
            level = decision.State switch { DwgScaleState.Ok => BatchRowLevel.Ok, DwgScaleState.Check or DwgScaleState.Assumed when settled => BatchRowLevel.Ok, DwgScaleState.Check or DwgScaleState.Assumed => BatchRowLevel.Warn, _ => BatchRowLevel.Error };
        }
        else
        {
            // Sources the dimension analysis does not cover (PDF and images through the import engine, DXF it could not read):
            // the file's unit and the numeric dimension overrides of the older analysis.
            bool known = drawing.Stats.TryGetValue("units_known", out var k) && k.ValueKind == JsonValueKind.True;
            real = known ? width : 0;
            level = BatchRowLevel.Neutral;
            if (drawing.Stats.TryGetValue("dimension_scale", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetDouble(out double factor)) { real = width * factor; level = BatchRowLevel.Warn; }
            if (drawing.Stats.TryGetValue("dimension_scale_conflict", out var conflict) && conflict.ValueKind == JsonValueKind.True) { real = 0; level = BatchRowLevel.Error; }
            scaleSentence = drawing.Stats.TryGetValue("dimension_scale_message", out var m) ? m.GetString() ?? "" : DwgTexts.T(DwgTexts.ScaleCheck, language);
            if (real <= 0) { scaleSentence += " " + DwgTexts.T(DwgTexts.EnterRealWidth, language); level = BatchRowLevel.Error; }
        }
        // 2.7.29: contours that cannot be made into parts (they cross each other, or are too complex) are no longer an exception that turns the row red with an error text: the row
        // is yellow, says what is wrong and sends the operator to the single cleaner to choose the contours.
        List<Part>? parts = null; string contourProblem = ""; int touches = 0;
        try { parts = DrawingContours.MakeParts(selected.Select(c => c.Points), Math.Max(width, .001), "preview", out touches); }
        catch (ArgumentException ex) { contourProblem = DwgTexts.ExceptionText(ex, language); }
        if (contourProblem.Length == 0) contourProblem = DrawingGeometryConfidence.Reason(drawing, parts?.Count ?? 0, language);
        string viewWarning = drawing.Stats.TryGetValue("main_view_warning", out var vw) ? vw.GetString() ?? "" : "";
        string viewChoice = drawing.Stats.TryGetValue("main_view_choice", out var vc) ? vc.GetString() ?? "" : "";
        // Several similar views and none chosen: the row is blue and the numbers below are the program's guess, which nobody has confirmed.
        bool open = drawing.ViewChoiceOpen;
        if (open) level = BatchRowLevel.Choose;
        else if (viewWarning.Length > 0 && level == BatchRowLevel.Ok) level = BatchRowLevel.Warn;
        bool guessed = drawing.Stats.ContainsKey("selection_guess") && !drawing.ViewChosenByOperator;
        string guessNote = guessed && drawing.Stats.TryGetValue("selection_note", out var sn) ? sn.GetString() ?? "" : "";
        if (contourProblem.Length > 0) level = BatchRowLevel.Warn;
        else if (guessed && level == BatchRowLevel.Ok) level = BatchRowLevel.Warn;
        string text = contourProblem.Length > 0
            ? DwgTexts.Fmt(DwgTexts.ContourChoiceNeeded, language, contourProblem) + (open ? " " + DwgTexts.T(DwgTexts.ViewChoiceNeeded, language) : "") + " " + DwgTexts.Fmt(DwgTexts.ContoursSelected, language, selected.Count)
              + (guessNote.Length > 0 ? " " + guessNote : "") + " " + scaleSentence + (viewWarning.Length > 0 ? " " + viewWarning : "") + (viewChoice.Length > 0 ? " " + viewChoice : "")
            : (open ? DwgTexts.T(DwgTexts.ViewChoiceNeeded, language) + " " : "") + DwgTexts.Fmt(DwgTexts.PartsAndContours, language, parts!.Count, selected.Count) + " "
            + (drawing.Stats.ContainsKey("frame_removed") ? DwgTexts.T(DwgTexts.FrameRemoved, language) + " " : "")
            + (guessNote.Length > 0 ? guessNote + " " : "")
            + scaleSentence + (viewWarning.Length > 0 ? " " + viewWarning : "") + (viewChoice.Length > 0 ? " " + viewChoice : "");
        // 2.7.31 (Jüri 21.10, vastused 15–18): what the program went on with although it may not be right - an orange row the operator looks at; it is never green and
        // "Märgi kõik kasutatavad" leaves it alone. A blue row (view choice) and a red one keep their colour.
        // 2.7.34: puhtal detailijoonisel ei ole raami puudumine ega failist võetud ühik mm põhjus peatuda (joonise ühik on alati mm)
        var geometry = AttentionReasons(drawing, language, plain);
        var attention = (decision is { UnitProposed: true } && !plain ? new[] { DwgTexts.T(DwgTexts.AttentionUnit, language) } : Array.Empty<string>()).Concat(geometry).ToList();
        if (attention.Count > 0 && !open && level is BatchRowLevel.Ok or BatchRowLevel.Warn) level = BatchRowLevel.Attention;
        if (attention.Count > 0) text = string.Join(" ", attention) + " " + text;
        // 2.7.34: plokkide järgi võetud detail – detaili sisse jäänud joon (serv või paine) on tulemuse lahtris näha. Selline rida ja rida, mille
        // välismõõtu joonise mõõtude seas ei ole, on kollane: kasutaja vaatab üle (painutatud detail, vale vaade), „Lisa CAD“ seda ise ei lisa.
        if (drawing.Stats.TryGetValue("structured_note", out var blockNote) && blockNote.ValueKind == JsonValueKind.String) text += " " + blockNote.GetString();
        bool look = drawing.Stats.TryGetValue("structured_review", out var blockReview) && blockReview.ValueKind == JsonValueKind.True;
        if (look && level == BatchRowLevel.Ok) level = BatchRowLevel.Warn;
        var lines = new List<string> { text };
        if (touches > 0) lines.Add(DwgTexts.Fmt(DwgTexts.ContoursTouch, language, touches));
        if (open)
            foreach (var v in drawing.ViewCandidates)
                lines.Add(DwgTexts.Fmt(DwgTexts.ViewLine, language, v.Index + 1, v.ContourId + 1, v.Recommended ? ", " + DwgTexts.T(DwgTexts.ViewSuggested, language) : "",
                    v.DrawnWidth.ToString("0.#", CultureInfo.InvariantCulture), v.DrawnHeight.ToString("0.#", CultureInfo.InvariantCulture), v.SizeSentenceIn(language), v.Dimensions, v.Holes));
        if (decision != null) { lines.AddRange(decision.Warnings); lines.AddRange(decision.Notes); }
        if (drawing.Stats.TryGetValue("warnings", out var w) && w.ValueKind == JsonValueKind.Array)
            lines.AddRange(w.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0));
        return new Analysis(drawing, width, height, real, decision?.State, text, string.Join(Environment.NewLine, lines.Distinct()), level, contourProblem, geometry.Count > 0, settled && contourProblem.Length == 0, look);
    }

    /// <summary>The sentences of an orange row about the geometry (2.7.31): 3D or region objects left out, no paper frame found in a DWG, proxy objects or tables skipped.</summary>
    private static List<string> AttentionReasons(PreparedDrawing drawing, string language, bool plain = false)
    {
        int Count(string key) => drawing.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;
        var reasons = new List<string>();
        if (Count("three_d_objects") is > 0 and var solids) reasons.Add(DwgTexts.Fmt(DwgTexts.AttentionThreeD, language, solids));
        if (!plain && drawing.Stats.TryGetValue("no_frame", out var frame) && frame.ValueKind == JsonValueKind.True && !drawing.ViewChosenByOperator) reasons.Add(DwgTexts.T(DwgTexts.AttentionNoFrame, language));
        if (Count("skipped_entities") is > 0 and var skipped) reasons.Add(DwgTexts.Fmt(DwgTexts.AttentionSkipped, language, skipped));
        return reasons;
    }

    public void Assign(Analysis analysis)
    {
        contourProblem = analysis.ContourProblem; geometryAttention = analysis.GeometryAttention; plainDrawing = analysis.Plain; blockLook = analysis.Look; unit = ""; Drawing = analysis.Drawing; ManualParts = null; Reviewed = false; scaleEdited = false;
        analysedStatus = analysis.Status; analysedDetail = analysis.Detail;
        SourceWidth = analysis.SourceWidth; SourceHeight = analysis.SourceHeight;
        ScaleState = analysis.ScaleState;
        SetRealWidth(analysis.RealWidth, byOperator: false);
        Status = analysis.Status; Detail = analysis.Detail; Level = analysis.Level;
        Raise(nameof(ScaleBlocked), nameof(SizeText), nameof(UnitProposed), nameof(UnitSelectable), nameof(UnitText), nameof(GeometryAttention));
    }

    /// <summary>The analysis of a drawing into this row (see <see cref="Compute"/>).</summary>
    public void Apply(PreparedDrawing drawing) => Assign(Compute(drawing));

    /// <summary>The operator's choice between the similar views of the drawing (the confirming button of the picker): the part and its size are those of the
    /// chosen view, the scale is the one that view's own dimensions give (a scale typed earlier belonged to another view and is dropped), and the row
    /// is ticked as checked - the button is the confirmation - unless something else still asks for a look (scale unknown, weak evidence).
    /// When the view cannot be made into parts the row stays as it was and the exception tells why.</summary>
    public void ChooseView(int index)
    {
        if (Drawing == null || index < 0 || index >= Drawing.ViewCandidates.Count) throw new ArgumentOutOfRangeException(nameof(index), DwgTexts.T(DwgTexts.ViewMissing, DwgTexts.Language));
        var drawing = Drawing;
        int active = drawing.ActiveView; bool chosen = drawing.ViewChosenByOperator;
        var stats = new Dictionary<string, JsonElement>(drawing.Stats);
        try
        {
            DrawingContourSelection.ChooseView(drawing, index);
            var analysis = Compute(drawing);
            // a view that cannot be made into parts is refused with the reason and the row stays as it was (Compute describes such a selection instead of throwing since 2.7.29)
            if (analysis.ContourProblem.Length > 0) throw new ArgumentException(analysis.ContourProblem);
            Assign(analysis);
        }
        catch (Exception)
        {
            DrawingContourSelection.SelectCandidate(drawing, active);
            drawing.ViewChosenByOperator = chosen;
            drawing.Stats.Clear(); foreach (var entry in stats) drawing.Stats[entry.Key] = entry.Value;
            throw;
        }
        Reviewed = !ScaleBlocked && !NeedsLook && realWidth > 0 && double.IsFinite(realWidth);
    }

    /// <summary>Clears the result of an earlier run before the file is analysed again.</summary>
    public void Reset()
    {
        Reviewed = false; contourProblem = ""; geometryAttention = false; plainDrawing = false; blockLook = false; unit = ""; ManualParts = null; Drawing = null; scaleEdited = false; ScaleState = null; analysedStatus = analysedDetail = "";
        SourceWidth = SourceHeight = 0; SetRealWidth(0, byOperator: false);
        Level = BatchRowLevel.Neutral; Detail = "";
    }

    /// <summary>The row after a failed analysis: the reason in words the operator can act on (the full exception is in the log).</summary>
    public void Fail(string reason, string detail)
    {
        Status = reason; Detail = detail; Level = BatchRowLevel.Error;
    }

    /// <summary>The operator confirmed the file in the single cleaner: its parts are used as they are.</summary>
    public void Confirm(List<Part> parts)
    {
        ManualParts = parts;
        if (parts.Count == 1) SetRealWidth(parts[0].WidthMm, byOperator: false);
        scaleEdited = true; analysedStatus = analysedDetail = ""; Raise(nameof(ScaleBlocked));
        Reviewed = true;
        Status = DwgTexts.Fmt(DwgTexts.ConfirmedInSingle, DwgTexts.Language, parts.Count); Detail = Status; Level = BatchRowLevel.Ok;
        Raise(nameof(UnitProposed), nameof(UnitSelectable), nameof(UnitText), nameof(GeometryAttention));
    }
}

/// <summary>Sequential, cancellable cleanup with a separate scale decision for every file.</summary>
public sealed partial class DrawingBatchPreparationWindow : Window
{
    private readonly ObservableCollection<BatchDrawingRow> rows = new();
    private readonly DataGrid table = new() { AutoGenerateColumns=false, CanUserAddRows=false, SelectionMode=DataGridSelectionMode.Single, RowHeight=double.NaN, MinRowHeight=40 };
    private readonly TextBlock status = new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,0) };
    private readonly DrawingOutputFolder outputFolder = new();
    internal string OutputDirectory { get => outputFolder.SelectedFolder; set => outputFolder.SelectedFolder = value; }
    private readonly Button choose=new(){Content="Vali DWG/DXF-failid…"}, analyze=new(){Content="Puhasta kõik"}, review=new(){Content="Vaata / paranda valitut"},
        newBatch=new(){Content="Uus pakk / lähtesta reeglid"}, pickView=new(){Content="Vali vaade…",ToolTip="Joonisel on mitu sarnast vaadet: vali tabelist fail ja otsusta, milline vaade on lõigatav detail."},
        export=new(){Content="Salvesta kontrollitud DXF-id…"}, add=new(){Content="Lisa kontrollitud kalkulatsiooni"}, stop=new(){Content="Peata",IsEnabled=false};
    // The files whose drawing has several similar views come out of the table into a list of their own (Jüri 08.10): the view is chosen there.
    private readonly ObservableCollection<BatchDrawingRow> viewRows = new();
    private readonly ListBox viewList = new() { MaxHeight = 120, DisplayMemberPath = nameof(BatchDrawingRow.ViewChoiceSummary) };
    private readonly Border viewPanel = new() { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(0), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly TextBlock viewPanelTitle = new() { Text = "Vajab vaate valikut", FontWeight = FontWeights.SemiBold };
    private CancellationTokenSource? cts;
    private readonly DataGridComboBoxColumn unitColumn = new() { Width = 70 };
    private bool busy;
    private readonly CheckBox markAll=new(){Content="Märgi kõik kasutatavad",Margin=new Thickness(8,8,8,8),VerticalAlignment=VerticalAlignment.Center};
    public List<Part> ResultParts { get; private set; } = new();

    public DrawingBatchPreparationWindow() : this(null) { }
    public DrawingBatchPreparationWindow(IEnumerable<string>? initialFiles)
    {
        Title="Mitme DWG/DXF-i automaatne puhastus"; Width=1280; Height=720; MinWidth=900; MinHeight=500; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty,"Theme.Named.BgBrush"); SetResourceReference(ForegroundProperty,"Theme.Named.TextBrush");
        var root=new DockPanel { Margin=new Thickness(16) }; Content=root;
        var top=new StackPanel(); DockPanel.SetDock(top,Dock.Top); root.Children.Add(top);
        top.Children.Add(new TextBlock { Text="Puhasta joonised korraga", FontSize=24, FontWeight=FontWeights.SemiBold });
        top.Children.Add(new TextBlock { Text="Tekst ja mõõduelemendid eemaldatakse lõikekontuuridest. Mõõtkava tuletatakse joonise mõõtudest (näidatud väärtus ÷ joonistatud pikkus) ja näidatakse eraldi veerus; kui seda ei saa usaldada, on rida punane ja mõõtkava tuleb sisestada. Kui joonisel on mitu sarnast vaadet, ilmub fail eraldi loendisse „Vajab vaate valikut”: lõigatava vaate valid ise. Kontrolli iga faili kontuure, mõõtkava ja suurust ning märgi „Kontrollitud”. Ebaselgeid faile saab avada üksikpuhastajas. Originaalid jäävad alles.", TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,12) });
        top.Children.Add(outputFolder);
        var actions=new WrapPanel(); foreach(var b in new[]{choose,newBatch,analyze,review,pickView,stop}) { b.Margin=new Thickness(0,0,8,8); actions.Children.Add(b); } top.Children.Add(actions);
        actions.Children.Add(markAll); markAll.Checked+=(_,_)=>SetReviewedAll(true); markAll.Unchecked+=(_,_)=>SetReviewedAll(false);
        BuildViewPanel(); top.Children.Add(viewPanel);
        var bottom=new StackPanel(); DockPanel.SetDock(bottom,Dock.Bottom); root.Children.Add(bottom);
        var finish=new WrapPanel(); foreach(var b in new[]{export,add}) { b.Margin=new Thickness(0,8,8,0); finish.Children.Add(b); } bottom.Children.Add(finish); bottom.Children.Add(status);
        table.ItemsSource=rows;
        table.BeginningEdit+=OnBeginningEdit;
        BuildColumns(root);
        choose.Click+=(_,_)=>Choose(); newBatch.Click+=(_,_)=>ResetBatch(); analyze.Click+=async(_,_)=>await Guarded(DwgTexts.ActionClean,StartAnalysis); review.Click+=(_,_)=>Review(); pickView.Click+=(_,_)=>PickView(); stop.Click+=(_,_)=>{cts?.Cancel();CancelRoleReanalysis();}; export.Click+=(_,_)=>Export();
        table.SelectionChanged+=(_,_)=>Enable();
        add.Click+=(_,_)=> { try { ResultParts=ConfirmedParts().SelectMany(x=>x.Parts).ToList(); DialogResult=true; } catch(Exception ex) { status.Text=DwgTexts.ExceptionText(ex,DwgTexts.Language); } };
        InitGuidance();
        if(initialFiles!=null)
        {
            foreach(string path in initialFiles.Distinct(StringComparer.OrdinalIgnoreCase))AddRow(path);
            Loaded+=async(_,_)=>{ await Guarded(DwgTexts.ActionAddCad,StartAnalysis); AfterFirstAnalysis(); };
        }
        Closing+=(_,_)=>cts?.Cancel(); Enable();
    }

    /// <summary>An <c>async void</c> handler has nobody to catch what it throws: everything is logged and shown on the status line instead of ending the program.</summary>
    private async Task Guarded(string action, Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex)
        {
            try { AppLogger.LogException("Puhastaja", ex, action); } catch (Exception) { }
            string language = DwgTexts.Language;
            status.Text = DwgTexts.Fmt(DwgTexts.UnexpectedError, language, DwgTexts.T(action, language), DwgTexts.ExceptionText(ex, language));
            busy = false; try { Enable(); } catch (Exception) { }
        }
    }

    /// <summary>A cell is not edited when the number in it is not the operator's to change yet: a file confirmed in the single cleaner (its size is final there) and a file
    /// that waits for the choice of a view (it shows no number of the program's guess; the scale and width follow the chosen view).</summary>
    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is not BatchDrawingRow row) return;
        if (e.Column == unitColumn)
        {
            if (!row.UnitSelectable) { e.Cancel = true; status.Text = DwgTexts.Fmt(DwgTexts.UnitNotSelectable, DwgTexts.Language, row.Name); }
            return;
        }
        if (e.Column is not DataGridTextColumn) return;
        if (row.ManualParts != null) { e.Cancel = true; status.Text = DwgTexts.T(DwgTexts.EditConfirmed, DwgTexts.Language); }
        else if (row.NeedsViewChoice) { e.Cancel = true; status.Text = DwgTexts.Fmt(DwgTexts.EditNeedsView, DwgTexts.Language, row.Name); }
    }

    private void BuildColumns(DockPanel root)
    {
        Style Cell(bool center)
        {
            var style=new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));
            style.Setters.Add(new Setter(TextBlock.PaddingProperty,new Thickness(6,4,6,4)));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding(nameof(BatchDrawingRow.Detail))));
            if(center){ style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Center)); style.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.Bold)); }
            void On(BatchRowLevel level,string foreground,string background)
            {
                var trigger=new DataTrigger { Binding=new Binding(nameof(BatchDrawingRow.Level)), Value=level };
                trigger.Setters.Add(new Setter(TextBlock.ForegroundProperty,new DynamicResourceExtension(foreground)));
                trigger.Setters.Add(new Setter(TextBlock.BackgroundProperty,new DynamicResourceExtension(background)));
                style.Triggers.Add(trigger);
            }
            On(BatchRowLevel.Ok,"Theme.Named.SuccessBrush","Theme.Named.SuccessBgBrush");
            On(BatchRowLevel.Warn,"Theme.Named.WarningBrush","Theme.Named.WarningBgBrush");
            On(BatchRowLevel.Error,"Theme.Named.DangerBrush","Theme.Named.DangerBgBrush");
            On(BatchRowLevel.Choose,"Theme.Named.AccentBrush","Theme.Named.AccentLightBrush");
            On(BatchRowLevel.Attention,"Theme.Named.AttentionBrush","Theme.Named.AttentionBgBrush");
            return style;
        }
        FrameworkElement Header(string text,string tip)=>new TextBlock { Text=text, ToolTip=tip };
        table.Columns.Add(new DataGridCheckBoxColumn { Header="Kontrollitud", Binding=new Binding(nameof(BatchDrawingRow.Reviewed)), Width=100 });
        table.Columns.Add(new DataGridTextColumn { Header=Header("Olek","Roheline = probleeme ei leitud, kinnita; oranž ! = programm jätkas hoiatusega (3D-objektid, raamita joonis, vahele jäänud objektid, pakutud ühik): vaata kontuurid üle ja märgi ise; kollane = kontrolli; punane = sisesta või paranda; sinine ⇄ = joonisel on mitu sarnast vaadet, vali vaade."), Binding=new Binding(nameof(BatchDrawingRow.LevelSymbol)), Width=48, IsReadOnly=true, ElementStyle=Cell(true) });
        table.Columns.Add(new DataGridTextColumn { Header="Fail", Binding=new Binding(nameof(BatchDrawingRow.Name)), Width=190, IsReadOnly=true });
        table.Columns.Add(new DataGridTextColumn { Header=Header("Allika laius","Valitud kontuuride laius joonisel joonisühikutes (enne mõõtkava)."), Binding=new Binding(nameof(BatchDrawingRow.SourceWidthText)) { Mode=BindingMode.OneWay }, Width=90, IsReadOnly=true });
        table.Columns.Add(new DataGridTextColumn { Header=Header("Mõõtkava ×","Joonise mõõtkava: päris suurus ÷ joonistatud suurus (6 = joonis on 1:6). Muudatus arvutab tegeliku laiuse ja tühistab kinnituse."), Binding=new Binding(nameof(BatchDrawingRow.ScaleText)) { Mode=BindingMode.TwoWay, ValidatesOnExceptions=true, UpdateSourceTrigger=UpdateSourceTrigger.LostFocus }, Width=100 });
        table.Columns.Add(new DataGridTextColumn { Header=Header("Tegelik laius mm","Valitud kontuuride päris laius. Muudatus arvutab mõõtkava ja tühistab kinnituse."), Binding=new Binding(nameof(BatchDrawingRow.RealWidthText)) { Mode=BindingMode.TwoWay, ValidatesOnExceptions=true, UpdateSourceTrigger=UpdateSourceTrigger.LostFocus }, Width=130 });
        unitColumn.Header=Header("Ühik","Ühikuta ja mõõtudeta joonisel pakub programm mm. Kinnita või vali ühik (cm, m, in): valik arvutab mõõtkava ja tegeliku laiuse.");
        unitColumn.ItemsSource=BatchDrawingRow.Units;
        unitColumn.SelectedItemBinding=new Binding(nameof(BatchDrawingRow.UnitText)) { Mode=BindingMode.TwoWay, UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged };
        table.Columns.Add(unitColumn);
        table.Columns.Add(new DataGridTextColumn { Header=Header("Suurus mm","Valitud kontuuride päris laius × kõrgus (joonistatud suurus × mõõtkava)."), Binding=new Binding(nameof(BatchDrawingRow.SizeText)), Width=170, IsReadOnly=true });
        var resultColumn=new DataGridTextColumn { Header="Tulemus / kontrolli põhjus", Binding=new Binding(nameof(BatchDrawingRow.Status)), Width=450, MinWidth=320, ElementStyle=Cell(false), IsReadOnly=true };
        table.Columns.Add(resultColumn);
        double fixedWidth=100+48+190+90+100+70+130+170+24;
        table.SizeChanged+=(_,e)=>resultColumn.Width=new DataGridLength(Math.Max(320,e.NewSize.Width-fixedWidth));
        root.Children.Add(table);
    }

    private void Choose()
    {
        var dialog=new OpenFileDialog { Filter=DwgTexts.T(DwgTexts.PickFilter,DwgTexts.Language), Multiselect=true };
        if(dialog.ShowDialog(this)!=true)return;
        foreach(string path in dialog.FileNames) if(!rows.Any(r=>r.FilePath.Equals(path,StringComparison.OrdinalIgnoreCase))) AddRow(path);
        status.Text=DwgTexts.Fmt(DwgTexts.FilesChosen,DwgTexts.Language,rows.Count); Enable();
    }
    private void ResetBatch()
    {
        if(busy||activeGuidance!=null||openingGuidance||!roleReapply.IsCompleted)return;
        rows.Clear();viewRows.Clear();guidanceQueue.Clear();offeredGuidance.Clear();roleAnalyses.Clear();
        roleSession.StartBatch(Array.Empty<string>());ResultParts.Clear();markAll.IsChecked=false;
        status.Text=DwgTexts.Language=="en"?"New batch. Previous role rules and file decisions were cleared.":"Uus pakk. Eelmised joonte reeglid ja failide valikud on lähtestatud.";
        RefreshViewPanel();Enable();
    }
    private void AddRow(string path)
    {
        roleSession.AddFile(path);
        var row=new BatchDrawingRow { FilePath=path };
        // the tick that was refused: say why, and let the table show the row as it is (the check box must not stay ticked)
        row.Rejected+=(_,message)=>
        {
            status.Text=message;
            Dispatcher.BeginInvoke(new Action(()=>{ try { table.CommitEdit(DataGridEditingUnit.Row,true); table.Items.Refresh(); } catch(InvalidOperationException) { } }),System.Windows.Threading.DispatcherPriority.Background);
        };
        rows.Add(row);
    }
    private void Enable()
    {
        newBatch.IsEnabled=!busy&&activeGuidance==null&&!openingGuidance&&roleReapply.IsCompleted; markAll.IsEnabled=!busy;
        choose.IsEnabled=outputFolder.IsEnabled=!busy; table.IsEnabled=true; review.IsEnabled=activeGuidance==null&&!openingGuidance&&table.SelectedItem is BatchDrawingRow selectedRow&&selectedRow.Drawing!=null; analyze.IsEnabled=!busy&&rows.Count>0;
        pickView.IsEnabled=!busy&&table.SelectedItem is BatchDrawingRow {Drawing.ViewCandidates.Count:>1}; viewList.IsEnabled=!busy;
        export.IsEnabled=add.IsEnabled=!busy&&rows.Any(r=>r.Drawing!=null||r.ManualParts!=null); stop.IsEnabled=busy||!roleReapply.IsCompleted;
    }
    /// <summary>2.7.34 (Jüri 26.12.2026: „see peaks automaatselt need puhastama“): kui aken avati failidega („Lisa CAD“), märgitakse pärast esimest
    /// analüüsi kõik kasutatavad read ise. <see cref="AddWhenClear"/>: kui seejärel on iga rida märgitud – ükski fail ei vaja otsust –, lähevad
    /// detailid kohe kalkulatsiooni ja aken sulgub, nagu DXF-i otse lugedes. Kui mõni rida vajab otsust, jääb aken lahti ainult nende pärast.</summary>
    public bool AddWhenClear { get; init; }
    private void AfterFirstAnalysis()
    {
        if(busy||!IsVisible||rows.Count==0||rows.Any(r=>r.Drawing==null&&r.ManualParts==null&&r.Level!=BatchRowLevel.Error))return;   // analüüs jäi ära või peatati
        if(markAll.IsChecked==true)SetReviewedAll(true); else markAll.IsChecked=true;
        if(!AddWhenClear||!rows.All(r=>r.Reviewed)||activeGuidance!=null||openingGuidance||guidanceQueue.Count>0)return;
        try
        {
            ResultParts=ConfirmedParts().SelectMany(x=>x.Parts).ToList();
            AppLogger.Log("Puhastaja",$"Kõik {rows.Count} faili on selged: {ResultParts.Count} detaili lisati kalkulatsiooni ilma käsitsi kinnitamata.");
            DialogResult=true;
        }
        catch(Exception ex) { status.Text=DwgTexts.ExceptionText(ex,DwgTexts.Language); }
    }
    private void SetReviewedAll(bool selected)
    {
        if(busy)return;
        table.CommitEdit(DataGridEditingUnit.Cell,true); table.CommitEdit(DataGridEditingUnit.Row,true);
        int marked=0, blocked=0, looked=0, viewOpen=0, contourOpen=0, guessed=0, orange=0;
        string language=DwgTexts.Language;
        foreach(var row in rows)
        {
            // A file with several similar views waits for the operator's choice (its own list and button): it is never ticked here
            // 2.7.31: an orange row (3D objects, no frame, skipped objects, a proposed unit) is ticked only by the operator, after a look at its contours
            bool pickOpen=row.NeedsViewChoice, scaleOpen=row.ScaleBlocked, needsLook=row.NeedsLook, contoursOpen=row.NeedsContourChoice, guess=row.SelectionGuessed, attention=row.Level==BatchRowLevel.Attention;
            row.Reviewed=selected&&!pickOpen&&!contoursOpen&&!scaleOpen&&!needsLook&&!guess&&!attention&&(row.ManualParts is {Count:>0} || (row.Drawing!=null&&row.Drawing.Contours.Any(c=>c.Selected)&&double.IsFinite(row.RealWidth)&&row.RealWidth>0));
            if(row.Reviewed)marked++; else if(selected&&pickOpen)viewOpen++; else if(selected&&contoursOpen)contourOpen++; else if(selected&&scaleOpen)blocked++; else if(selected&&attention)orange++; else if(selected&&needsLook)looked++; else if(selected&&guess)guessed++;
        }
        status.Text=selected?DwgTexts.Fmt(DwgTexts.Ticked,language,marked,rows.Count)
            +(viewOpen>0?DwgTexts.Fmt(DwgTexts.TickedViews,language,viewOpen):"")
            +(blocked>0?DwgTexts.Fmt(viewOpen>0?DwgTexts.TickedScaleNext:DwgTexts.TickedScaleFirst,language,blocked):"")
            +(looked>0?DwgTexts.Fmt(viewOpen+blocked>0?DwgTexts.TickedLookNext:DwgTexts.TickedLookFirst,language,looked):"")
            +(contourOpen>0?DwgTexts.Fmt(viewOpen+blocked+looked>0?DwgTexts.TickedContoursNext:DwgTexts.TickedContoursFirst,language,contourOpen):"")
            +(guessed>0?DwgTexts.Fmt(viewOpen+blocked+looked+contourOpen>0?DwgTexts.TickedGuessNext:DwgTexts.TickedGuessFirst,language,guessed):"")
            +(orange>0?DwgTexts.Fmt(viewOpen+blocked+looked+contourOpen+guessed>0?DwgTexts.TickedAttentionNext:DwgTexts.TickedAttentionFirst,language,orange):"")+".":DwgTexts.T(DwgTexts.Unticked,language);
    }
    private async Task StartAnalysis()
    {
        if (busy || rows.Count == 0) return;
        if (!outputFolder.EnsureSelected(this)) return;
        await Analyze();
    }

    private async Task Analyze()
    {
        if(busy)return; markAll.IsChecked=false; busy=true; cts=new(); Enable();
        string workspace=Path.Combine(Path.GetTempPath(),"FinestSteelImport",Guid.NewGuid().ToString("N"));
        int done=0;
        string language=DwgTexts.Language;      // the texts of the whole run are in one language, the one of the interface when the run started
        try
        {
            foreach(var row in rows)
            {
                cts.Token.ThrowIfCancellationRequested();
                row.Reset(); row.Status=DwgTexts.T(DwgTexts.RowWorking,language); RefreshViewPanel();
                status.Text=DwgTexts.Fmt(DwgTexts.Cleaning,language,done+1,rows.Count,row.Name);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cts.Token); timeout.CancelAfter(TimeSpan.FromMinutes(3));
                try
                {
                    var request=new Dictionary<string,object> { ["input"]=row.FilePath, ["layers"]="", ["join_tolerance"]=.1, ["tolerance"]=.05 };
                    var drawing=await DrawingPreparationService.AnalyzeAsync(request,Path.Combine(workspace,done.ToString(CultureInfo.InvariantCulture)),timeout.Token,language);
                    drawing=await ApplyCurrentRoles(row,drawing,timeout.Token,language);
                    // the arithmetic of the row (parts, validation) runs off the window's thread; only the row's properties are set here
                    var analysis=await Task.Run(()=>BatchDrawingRow.Compute(drawing,language),timeout.Token);
                    if(!HasCurrentRoleRevision(row,drawing))continue;
                    row.Assign(analysis);
                    OfferGuidance(row);
                    // one line per file: when the operator reports a wrong size or scale, the log says what the program decided and why (the log lines are Estonian; the sentence of the row at the end is in the language of the row)
                    if(row.NeedsViewChoice)AppLogger.Log("Puhastaja",$"{row.Name}: {analysis.Level}, vajab vaate valikut ({drawing.ViewCandidates.Count} vaadet: {string.Join(" · ",drawing.ViewCandidates.Select(v=>v.SizeTextIn("et")))} mm). {analysis.Status}");
                    else AppLogger.Log("Puhastaja",$"{row.Name}: {analysis.Level}, {row.ScaleWordsIn("et")}, suurus {row.SizeTextIn("et")} mm. {analysis.Status}");
                }
                catch(OperationCanceledException) when(!cts.IsCancellationRequested)
                {
                    AppLogger.Log("Puhastaja",$"3 minuti ajapiir ületatud: {row.FilePath}");
                    row.Fail(DwgTexts.T(DwgTexts.RowTimeout,language),DwgTexts.T(DwgTexts.RowTimeoutDetail,language));
                }
                catch(OperationCanceledException)
                {
                    // "Peata" (or closing the window) while this file was being worked on: the row says so instead of staying on "Töötlen…"
                    row.Reset(); row.Status=DwgTexts.T(DwgTexts.RowStopped,language); row.Detail=DwgTexts.T(DwgTexts.RowStoppedDetail,language);
                    AppLogger.Log("Puhastaja",$"{row.Name}: peatatud operaatori poolt enne tulemust.");
                    throw;
                }
                catch(Exception ex)
                {
                    // Until 2.7.27 these rows were red and nothing was logged: the operator had no entry to send.
                    if(AppLogger.IsOutOfMemory(ex))AppLogger.LogOutOfMemory("Puhastaja",ex,row.FilePath); else AppLogger.LogException("Puhastaja",ex,row.FilePath);
                    row.Fail(DwgTexts.Fmt(DwgTexts.RowFailed,language,Describe(ex,language)),$"{ex.GetType().Name}: {DwgTexts.ExceptionText(ex,language)}{Environment.NewLine}{DwgTexts.T(DwgTexts.FileLabel,language)} {row.FilePath}{Environment.NewLine}{DwgTexts.T(DwgTexts.DetailsInLog,language)}");
                }
                if(row.Drawing==null&&!timeout.IsCancellationRequested)
                {
                    try {var source=await DrawingPreparationService.ReadSourceAsync(row.FilePath,Path.Combine(guidanceWorkspace,"rescue-"+done),timeout.Token,language);roleSession.Register(source);row.Drawing=new PreparedDrawing {Source=source};row.Drawing.Stats["geometry_review_required"]=JsonSerializer.SerializeToElement(true);OfferGuidance(row);}catch(OperationCanceledException){}catch(Exception){}
                }
                done++; table.Items.Refresh(); RefreshViewPanel();
            }
            int pending=rows.Count(r=>r.NeedsViewChoice);
            status.Text=DwgTexts.Fmt(DwgTexts.Analysed,language,done,rows.Count)
                +(pending>0?" "+DwgTexts.Fmt(DwgTexts.AnalysedPending,language,pending):"");
        }
        catch(OperationCanceledException) { status.Text=DwgTexts.Fmt(DwgTexts.Stopped,language,done,rows.Count); }
        finally
        {
            busy=false; cts.Dispose(); cts=null; RefreshViewPanel(); Enable();
            if(Directory.Exists(workspace))try { Directory.Delete(workspace,true); } catch(IOException) { } catch(UnauthorizedAccessException) { }
        }
    }

    /// <summary>The reason of a failed file in words for the operator.</summary>
    internal static string Describe(Exception ex, string? language = null)
    {
        language ??= DwgTexts.Language;
        return ex switch
        {
            OutOfMemoryException => DwgTexts.T(DwgTexts.OutOfMemory, language),
            InvalidDataException => DwgTexts.ExceptionText(ex, language),
            ArgumentException => DwgTexts.ExceptionText(ex, language),
            IOException => DwgTexts.ExceptionText(ex, language),
            _ => $"{ex.GetType().Name}: {ex.Message}"
        };
    }

    private async void Review()
    {
        if(table.SelectedItem is not BatchDrawingRow row) { status.Text=DwgTexts.T(DwgTexts.SelectFile,DwgTexts.Language); return; }
        await ReviewRoles(row);
    }
    private void BuildViewPanel()
    {
        viewPanel.SetResourceReference(Border.BorderBrushProperty,"Theme.Named.AccentBrush");
        viewPanel.SetResourceReference(Border.BackgroundProperty,"Theme.Named.AccentLightBrush");
        var content=new StackPanel(); viewPanel.Child=content;
        content.Children.Add(viewPanelTitle);
        content.Children.Add(new TextBlock { Text="Joonisel on mitu sarnast mõõdetud vaadet. Neid faile ei märgi „Märgi kõik kasutatavad”: vali faili juures vaade (topeltklõps või „Vali vaade…”), valik kinnitab rea.", TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,2,0,6) });
        viewList.ItemsSource=viewRows;
        viewList.SelectionChanged+=(_,_)=>{ if(viewList.SelectedItem is BatchDrawingRow row){ table.SelectedItem=row; table.ScrollIntoView(row); } };
        viewList.MouseDoubleClick+=(_,_)=>{ if(viewList.SelectedItem is BatchDrawingRow row)PickView(row); };
        content.Children.Add(viewList);
    }

    /// <summary>The list of the files that wait for a view choice: every file whose drawing has several similar views and no choice. Empty = hidden.</summary>
    private void RefreshViewPanel()
    {
        var open=rows.Where(r=>r.NeedsViewChoice).ToList();
        if(!open.SequenceEqual(viewRows))
        {
            viewRows.Clear(); foreach(var row in open)viewRows.Add(row);
        }
        viewPanelTitle.Text=open.Count>0?$"{UiLanguage.Translate("Vajab vaate valikut",SharedState.Settings?.Language)} ({open.Count})":UiLanguage.Translate("Vajab vaate valikut",SharedState.Settings?.Language);
        viewPanel.Visibility=open.Count>0?Visibility.Visible:Visibility.Collapsed;
    }

    /// <summary>"Vali vaade…": the picker for the selected file (or the one given); the chosen view is applied by <see cref="ApplyViewChoice"/>.</summary>
    private void PickView(BatchDrawingRow? row=null)
    {
        row??=table.SelectedItem as BatchDrawingRow;
        if(row?.Drawing==null||row.Drawing.ViewCandidates.Count<2){ status.Text=DwgTexts.T(DwgTexts.SelectFileWithViews,DwgTexts.Language); return; }
        var picker=new DrawingViewChoiceWindow(row.Drawing,row.Name) { Owner=this };
        if(picker.ShowDialog()!=true||picker.ChosenIndex<0)return;
        ApplyViewChoice(row,picker.ChosenIndex);
    }

    /// <summary>The operator confirmed a view for the file: the row takes the part and size of that view (see <see cref="BatchDrawingRow.ChooseView"/>).
    /// Public and free of dialogs: the picker only passes its index here.</summary>
    public void ApplyViewChoice(BatchDrawingRow row,int index)
    {
        string language=DwgTexts.Language;
        try
        {
            row.ChooseView(index);
            var candidate=row.Drawing!.ViewCandidates[index];
            AppLogger.Log("Puhastaja",$"{row.Name}: vaade {index+1}/{row.Drawing.ViewCandidates.Count} valitud (kontuur #{candidate.ContourId+1}), suurus {row.SizeTextIn("et")} mm, {row.ScaleWordsIn("et")}, kontrollitud: {(row.Reviewed?"jah":"ei")}.");
            status.Text=DwgTexts.Fmt(DwgTexts.ViewChosen,language,row.Name,index+1,row.Drawing.ViewCandidates.Count,row.SizeText)+(row.ScaleText.Length>0?"":", "+row.ScaleWords)
                +(row.Reviewed?DwgTexts.T(DwgTexts.ViewChosenTicked,language):DwgTexts.T(DwgTexts.ViewChosenCheck,language));
        }
        catch(Exception ex)
        {
            try { AppLogger.LogException("Puhastaja",ex,row.FilePath); } catch(Exception) { }
            status.Text=DwgTexts.Fmt(DwgTexts.ViewFailed,language,row.Name,DwgTexts.ExceptionText(ex,language));
        }
        table.Items.Refresh(); RefreshViewPanel(); Enable();
    }

    private List<(BatchDrawingRow Row,List<Part> Parts)> ConfirmedParts()
    {
        string language=DwgTexts.Language;
        if(!table.CommitEdit(DataGridEditingUnit.Cell,true)||!table.CommitEdit(DataGridEditingUnit.Row,true)) throw new InvalidOperationException(DwgTexts.T(DwgTexts.FixTable,language));
        var selected=rows.Where(r=>r.Reviewed).ToList();
        if(selected.Count==0)throw new InvalidOperationException(DwgTexts.T(DwgTexts.TickOne,language));
        var results=new List<(BatchDrawingRow,List<Part>)>();
        foreach(var row in selected)
        {
            if(row.NeedsViewChoice)throw new InvalidOperationException(DwgTexts.Fmt(DwgTexts.ChooseViewFirst,language,row.Name));
            ValidateGuidedSource(row);
            if(row.ManualParts!=null) { results.Add((row,row.ManualParts)); continue; }
            if(row.Drawing==null||!double.IsFinite(row.RealWidth)||row.RealWidth<=0)throw new InvalidOperationException(DwgTexts.Fmt(DwgTexts.NoContourOrWidth,language,row.Name));
            var parts=MakeGuidedParts(row);
            foreach(var p in parts) { p.SourceMeta["prepared_source"]=row.FilePath; p.SourceMeta["scale_confirmed"]=true; p.SourceMeta["drawing_scale"]=row.Scale; p.SourceMeta["preparation_stats"]=JsonSerializer.Serialize(row.Drawing.Stats); }
            results.Add((row,parts));
        }
        return results;
    }
    private void Export()
    {
        try
        {
            string language=DwgTexts.Language;
            var items=ConfirmedParts(); if(!outputFolder.EnsureSelected(this))return;
            string folder=outputFolder.CreateRunDirectory();
            var report=new List<object>(); int saved=0;
            foreach(var (row,parts) in items)
            {
                string target=Path.Combine(folder,$"{saved+1:D3}_{Path.GetFileNameWithoutExtension(row.FilePath)}_puhas.dxf");
                try { PreparedDxfExportService.Export(target,parts); saved++; report.Add(new { source=row.FilePath, output=target, parts=parts.Count, status="saved", scale=row.Scale, note=row.Status }); }
                catch(Exception ex) { AppLogger.LogException("Puhastaja",ex,target); report.Add(new { source=row.FilePath, output=target, status="failed", error=ex.Message }); }
            }
            File.WriteAllText(Path.Combine(folder,"puhastuse-aruanne.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions { WriteIndented=true }));
            status.Text=DwgTexts.Fmt(DwgTexts.Saved,language,saved,items.Count,folder);
        }
        catch(Exception ex) { status.Text=DwgTexts.ExceptionText(ex,DwgTexts.Language); }
    }
}
