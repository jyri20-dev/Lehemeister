using System.Globalization;
using DxfSorter.Bending;
using DxfSorter.Import;
using DxfSorter.StepImport;

namespace DxfSorter.Web.Services;

/// <summary>Imporditud detail Painutuse mõõtude tabelisse (nagu Windowsi BendCheckForm.ImportDrawing).</summary>
public sealed class ImportedProfile
{
    public List<FlangeRow> Rows = new();
    public double Width = double.NaN;
    public double Thickness = double.NaN;
    public IReadOnlyList<double> InnerRadii = Array.Empty<double>();
    public string Name = "detail";
    public string Note = "";
    /// <summary>Jooniselt leiti mitu profiili: kasutaja saab valida (DetectedProfile.Describe()).</summary>
    public List<DetectedProfile> Choices = new();
    /// <summary>STEP-i mudel (profiil või üldine lahtilaotus); null muudel juhtudel.</summary>
    public SheetMetalModel StepModel;
    public bool StepIsProfile;
    /// <summary>1.17.0: STEP-profiili tabeli paine → mudeli paine (painete järjekord pingi programmis).</summary>
    public List<int> StepBendReferences = new();
    /// <summary>STEP-profiilil on valtsitud osa sammudena (Windows stepRolledProfile): simulatsiooni ei tehta.</summary>
    public bool StepRolled;
    /// <summary>STEP-profiili ristlõige on kogu pikkuses sama (avadeta); muidu kontrollib simulatsioon ühte ristlõiget.</summary>
    public bool StepConstantSection;
    /// <summary>PDF-ist saadud laotus ilma painde andmeteta (ainult kontuur ja märgistus ekspordiks).</summary>
    public FlatPattern Layout;
    /// <summary>Karbi/kandiku laotus (paindejooned kahes suunas).</summary>
    public FlatDxfProfile Tray;
    /// <summary>Lõikekontuur ilma paindejoonteta: painded sisestab kasutaja, kontuuri saab kohe salvestada.</summary>
    public FlatBlank Blank;
}

/// <summary>PDF-i painutusvaade (Windowsi PdfBendDrawing): külgvaade, märgistatud laotus või ainult kontuur.</summary>
public enum PdfBendView
{
    Automatic,
    FoldedSide,
    FlatLayout,
}

public static class ImportWork
{
    private static string Fmt(double value) => BendWork.Fmt(value);

    public static bool IsStep(string file) => WebApp.Ext(file) is ".step" or ".stp";

    // ---- STEP ----

    public static Func<double, double, int> Rolled(int steps) => (angle, radius) => steps;

    public static ImportedProfile FromStep(string file, int rolledSteps)
    {
        var model = SheetMetalModel.Load(file);
        var outcome = new ImportedProfile { StepModel = model, Name = Path.GetFileNameWithoutExtension(file), Thickness = Math.Round(model.Thickness, 2) };
        // Valtsitud osad ja kinnipressitud tagasipöörded (raadius ≈ 0, eraldi tööriistad) ei määra tööriista raadiust.
        outcome.InnerRadii = model.Bends.Where(b => !b.IsRolled && !ClosedHem.IsHem(b.Angle)).Select(b => b.InnerRadius).ToList();
        string reason = null;
        var profile = Unfolder.TryProfile(model, ref reason, Rolled(rolledSteps));
        outcome.StepIsProfile = profile != null;
        if (profile != null) outcome.StepBendReferences = profile.BendReferences.Select(r => r.BendIndex).ToList();
        outcome.StepRolled = profile != null && profile.RolledBends > 0;
        outcome.StepConstantSection = profile != null && profile.IsConstantSection;
        if (profile != null)
        {
            outcome.Rows = ProfileWork.RowsFrom(profile.Flanges.Select(f => new BendFlange { Length = Math.Round(f.Length, 2), BendAngle = Math.Round(f.BendAngle, 2), Up = f.Up }).ToList());
            outcome.Width = Math.Round(profile.Width, 1);
            outcome.Note = "STEP: " + outcome.Name + " — " + (profile.Flanges.Count - 1) + " painet, paksus " + Fmt(model.Thickness) + " mm. Ääred on tabelisse pandud automaatselt." +
                           (profile.IsConstantSection ? "" : " Detailil on avad või väljalõiked: tegelik kontuur on lahtilaotuse pildil ja STEP-i DXF-is.") +
                           (profile.Warnings.Count > 0 ? " " + string.Join(" ", profile.Warnings.Distinct()) : "");
        }
        else
        {
            outcome.Note = "STEP: " + outcome.Name + " — üldine lahtilaotus (" + reason + "), paksus " + Fmt(model.Thickness) + " mm. Äärte tabelit ja simulatsiooni selle detaili jaoks ei kasutata.";
        }
        return outcome;
    }

    public static int DefaultRolledSteps(SheetMetalModel model)
    {
        var rolled = model?.Bends.FirstOrDefault(b => b.IsRolled);
        return rolled == null ? 8 : Math.Clamp(StepBending.DefaultRolledSteps(rolled.Angle, rolled.InnerRadius, model.Thickness), 2, 40);
    }

    // ---- Pinnalaotuse DXF (paindejoontega) ----

    /// <summary>Paindejoontega laotus → välismõõdud valitud tööriistade järgi (BendCheckForm.LoadFlatDxf + OuterLengthsFromFlat).</summary>
    public static ImportedProfile FromFlatProfile(FlatDxfProfile profile, string name, BendSetup setup, string sourceText)
    {
        if (profile.IsTray) return new ImportedProfile { Tray = profile, Name = name, Width = profile.Width, Note = sourceText + " · karp/kandik: paindejooned kahes suunas." };
        var strips = profile.StripWidths;
        var assumed = strips.Select(length => new BendFlange { Length = length, BendAngle = 90, Up = true }).ToList();
        var problem = BendCalculator.Validate(assumed, setup);
        if (problem != null) throw new InvalidDataException(problem);
        // Paindetsooni keskkoht jagab mahaarvamise võrdselt kummagi naaberääre vahel.
        var deductions = BendCalculator.Calculate(assumed, DimensionMode.Outer, setup).Bends;
        var values = new List<double>();
        for (var i = 0; i < strips.Length; i++)
        {
            var before = i > 0 ? deductions[i - 1].Deduction / 2 : 0;
            var after = i < deductions.Length ? deductions[i].Deduction / 2 : 0;
            var outer = strips[i] + before + after;
            if (Math.Round(outer, 2) <= 0) throw new InvalidDataException("Valitud tööriistadega ei saanud DXF-laotusest positiivseid ääremõõte.");
            values.Add(Math.Round(outer, 2));
            if (i < strips.Length - 1) values.Add(90);
        }
        return new ImportedProfile
        {
            Rows = ProfileWork.RowsFrom(values.ToArray()), Width = profile.Width, Name = name,
            Note = sourceText + " · " + Fmt(profile.FlatLength) + " × " + Fmt(profile.Width) + " mm · " + profile.BendPositions.Length + " paindejoont." +
                   (profile.AssumedMillimeters ? " DXF-is puudus ühik, kasutatud on millimeetreid." : "") +
                   " Välismõõdud on hinnatud valitud materjali, paksuse ja tööriistade järgi. Algväärtus on 90° üles: muuda tabelis nurka, suunda või mõõtu.",
        };
    }

    /// <summary>Lõikelaiused → välismõõdud (BendCheckForm.OuterLengthsFromFlat): paindetsooni keskkoht jagab mahaarvamise naaberäärte vahel.</summary>
    public static double[] FromFlatProfile(double[][] stripsOnly, BendSetup setup)
    {
        var strips = stripsOnly[0];
        var assumed = strips.Select(length => new BendFlange { Length = length, BendAngle = 90, Up = true }).ToList();
        var problem = BendCalculator.Validate(assumed, setup);
        if (problem != null) throw new InvalidDataException(problem);
        var deductions = BendCalculator.Calculate(assumed, DimensionMode.Outer, setup).Bends;
        var outer = new double[strips.Length];
        for (var i = 0; i < strips.Length; i++)
        {
            var before = i > 0 ? deductions[i - 1].Deduction / 2 : 0;
            var after = i < deductions.Length ? deductions[i].Deduction / 2 : 0;
            outer[i] = strips[i] + before + after;
            if (Math.Round(outer[i], 2) <= 0) throw new InvalidDataException("Valitud tööriistadega ei saanud DXF-laotusest positiivseid ääremõõte.");
        }
        return outer;
    }

    public static ImportedProfile FromFlatDxf(string file, BendSetup setup)
    {
        var profile = FlatDxfProfile.Load(file);
        var source = "DXF-laotus" + (string.IsNullOrEmpty(profile.SourceVersion) ? "" : " " + profile.SourceVersion);
        return FromFlatProfile(profile, Path.GetFileNameWithoutExtension(file), setup, source);
    }

    // ---- Lõikekontuur ilma paindejoonteta (BendCheckForm.Blank) ----

    public static ImportedProfile FromBlank(string file)
    {
        var blank = FlatBlank.Load(file);
        var facts = FactsFor(file, blank.Document);
        var lines = new List<string> { "Lõikekontuur jooniselt · " + blank.Describe() };
        if (facts.Any) lines.Add(facts.Describe());
        if (facts.FlatLength > 0)
        {
            var gap = Math.Abs(facts.FlatLength - blank.Length);
            lines.Add(gap <= 1 ? "Joonise laotusmõõt ja mõõdetud kontuur langevad kokku (vahe " + Fmt(gap) + " mm)."
                : "NB! Joonisel on laotus " + Fmt(facts.FlatLength) + " mm, kontuurist mõõdetud " + Fmt(blank.Length) + " mm (vahe " + Fmt(gap) + " mm). Kontrolli, kas DXF on sama detaili laotus.");
        }
        if (facts.Radii.Count > 1)
            lines.Add("Joonisel on mitu raadiust (" + string.Join("; ", facts.Radii.Select(r => "R" + Fmt(r))) + "): tööriistad on valitud väikseima järgi, teised painded vaata eraldi üle.");
        lines.Add("Paindejooni failis ei ole: sisesta ääremõõdud ja nurgad tabelisse, siis arvutab programm mahaarvamised. Joonise lõikekontuuri saad salvestada kohe.");
        return new ImportedProfile
        {
            Blank = blank, Name = Path.GetFileNameWithoutExtension(file), Width = Math.Round(blank.Width, 2),
            Thickness = facts.Thickness > 0 ? facts.Thickness : double.NaN,
            InnerRadii = facts.Radii.Count > 0 ? new[] { facts.Radii.Min() } : Array.Empty<double>(),
            Note = string.Join(" ", lines),
        };
    }

    // ---- Külgvaade (DXF/DWG) ----

    public static ImportedProfile FromSide(string file, string flatProblem)
    {
        List<DetectedProfile> profiles;
        try
        {
            profiles = BendProfileDetector.DetectFile(file);
        }
        catch (InvalidDataException ex) when (flatProblem != null)
        {
            throw new InvalidDataException("Joonist ei saanud avada pinnalaotuse ega külgvaatena. DXF-laotus: " + flatProblem + " Külgvaade: " + ex.Message, ex);
        }
        if (profiles.Count == 0)
            throw new InvalidDataException("Jooniselt ei leitud painutusprofiili. Külgvaates peab lehe paindel olema sise- ja väliskaar." + (flatProblem == null ? "" : " DXF-laotus: " + flatProblem));
        var facts = FactsFor(file);
        if (facts.Thickness > 0)
        {
            var matching = BendProfileDetector.MatchingThickness(profiles, facts);
            if (matching.Count == 0)
                throw new InvalidDataException("Jooniselt leitud külgvaade ei klapi joonisega: leitud lehe paksus " + Fmt(profiles.Min(p => p.Thickness)) + "…" + Fmt(profiles.Max(p => p.Thickness)) +
                    " mm, joonisel on kirjas " + Fmt(facts.Thickness) + " mm. Küllap on see joonisleht (nurgatempel ja lõiked), mitte detaili külgvaade. Ava lahtilaotuse DXF või joonista külgvaade eraldi failina.");
            profiles = matching;
        }
        var outcome = FromDetected(profiles[0], Path.GetFileNameWithoutExtension(file), null);
        outcome.Choices = profiles;
        return outcome;
    }

    public static ImportedProfile FromDetected(DetectedProfile profile, string name, double? bendLength)
    {
        var flanges = profile.Flanges.Select(f => new BendFlange { Length = Math.Round(f.Length, 2), BendAngle = Math.Round(f.BendAngle, 2), Up = f.Up }).ToList();
        return new ImportedProfile
        {
            Rows = ProfileWork.RowsFrom(flanges), Thickness = profile.Thickness, InnerRadii = profile.InnerRadii, Name = name,
            Width = bendLength ?? double.NaN,
            Note = (bendLength.HasValue ? "PDF-külgvaade" : "Külgvaade") + " · " + profile.Describe() + ", siseraadius " + string.Join(" / ", profile.InnerRadii.Select(Fmt)) + " mm. " +
                   (bendLength.HasValue ? "Painde pikkus " + Fmt(bendLength.Value) + " mm." : "Sisesta painde pikkus ja vali tööriistad.") +
                   (profile.Warnings.Count > 0 ? " " + string.Join(" ", profile.Warnings.Distinct()) : ""),
        };
    }

    /// <summary>Joonise andmed (paksus) DXF/DWG tekstidest ja kõrval olevast PDF-ist (BendCheckForm.DrawingFactsFor).</summary>
    private static DrawingFacts FactsFor(string file, netDxf.DxfDocument document = null)
    {
        var text = new System.Text.StringBuilder();
        var pdf = DrawingMaterial.CompanionPdf(file);
        if (pdf != null)
        {
            try { text.AppendLine(PdfImporter.PlainText(pdf)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        try
        {
            if (document != null) text.AppendLine(DrawingFacts.TextFromDocument(document));
            else if (WebApp.Ext(file) == ".dxf") text.AppendLine(DrawingFacts.TextFromDocument(netDxf.DxfDocument.Load(file)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
        return DrawingFacts.FromText(text.ToString());
    }

    // ---- Ainult PDF ----

    /// <summary>PDF ilma DXF-ita (Windowsi ImportForm "PDF Painutusse"): külgvaade, paindejoontega laotus või ainult kontuur.</summary>
    public static ImportedProfile FromPdf(string file, int page, double scale, PdfBendView view, double bendLength, BendSetup setup)
    {
        var drawing = PdfImporter.Import(file, new PdfImportOptions { Page = page, ScaleFactor = scale, IncludeTexts = false, BendingGeometry = true });
        var document = drawing.ToDxf(false);
        var name = Path.GetFileNameWithoutExtension(file);
        var marked = document.Layers.Contains(FlatPatternExport.BendLayer);
        if (marked && view != PdfBendView.FoldedSide)
        {
            try
            {
                return FromFlatProfile(FlatDxfProfile.FromDrawing(document), name, setup, "PDF-laotus");
            }
            catch (InvalidDataException)
            {
                // Keerukama kujuga laotuse puhul kasutatakse allpool algset kontuuri.
            }
        }
        if (view == PdfBendView.FoldedSide || (view == PdfBendView.Automatic && !marked))
        {
            var profiles = BendProfileDetector.DetectDrawing(document, view == PdfBendView.Automatic);
            if (view == PdfBendView.Automatic) profiles = profiles.Where(p => p.Certain).ToList();
            if (profiles.Count > 0)
            {
                if (!(bendLength >= 1)) throw new InvalidDataException("PDF-is on külgvaade: sisesta painde pikkus (mm) ja ava uuesti.");
                var outcome = FromDetected(profiles[0], name, bendLength);
                outcome.Choices = profiles;
                return outcome;
            }
            if (view == PdfBendView.FoldedSide)
                throw new InvalidDataException("PDF-ist ei leitud paaris paindekaarte. Kontrolli lehte ja mõõtkava.");
            if (view == PdfBendView.Automatic)
            {
                // Windowsis saab ala piiritleda; veebis proovitakse kogu lehte laotusena.
            }
        }
        var layout = BendDrawingLayout.FromDrawing(document);
        return new ImportedProfile { Layout = layout, Name = name, Note = "PDF-laotus · " + Fmt(layout.Width) + " × " + Fmt(layout.Height) + " mm · " + layout.Holes.Count + " ava · " + layout.BendLines.Count + " märgistusjoont. Kontuur on ekspordiks valmis; painde andmeid PDF-ist ei saadud." };
    }
}
