using System.Globalization;
using System.Text;
using DxfSorter.Bending;

namespace DxfSorter.Web.Services;

/// <summary>Mõõtude tabeli rida: äär (mm või x), "sirgelt" mõõdetud, sellele järgnev paine (nurk sirgest, suund).</summary>
public sealed class FlangeRow
{
    public string Length { get; set; } = "50";
    public bool Straight { get; set; }
    public string Angle { get; set; } = "90";
    public bool Up { get; set; } = true;
}

/// <summary>Mõõtude/joonistuse arvutuse tulemus (sama mis Windowsi BendCheckForm.RecalculateNow).</summary>
public sealed class ProfileResult
{
    public FlatResult Current;
    /// <summary>1.17.0: simulatsioon kontrollis kasutaja määratud painete järjekorda (mitte automaatset).</summary>
    public bool OwnOrder;
    public BendSetup Setup;
    public List<BendFlange> Flanges;
    public DimensionMode Mode;
    public double Width;
    public string Problem;
    public string Solved = "";
    public int UnknownRow = -1;
    public Dictionary<int, string> Computed = new();
    public List<string> ProjectionNotes = new();
    public BendCalculator.MachineVerdict Verdict;
    public List<BendProtocolRow> Protocol = new();
    public BendTools Contours;
    public BendToolSet Tools;
    public SimulationResult Plan;
    public SimulationState SimState = SimulationState.NotRun;
    public string SimNote = "";
    public string SimOrder = "";
    public BendCheckStatus Status;
    public double TableFlat = double.NaN;
    public bool UsesVerified;
}

/// <summary>
/// Käsitsi sisestatud või joonistatud profiil (ääred ja painded) → pinnalaotus, pingi kontroll, kokkupõrke simulatsioon ja protokoll.
/// Sama arvutus ja samad andmed (kinnitused, pingi tabelid) mis Windowsi Painde kontrollis.
/// </summary>
public static class ProfileWork
{
    public static string Fmt(double value) => BendWork.Fmt(value);
    private static string F2(double value) => value.ToString("0.00", CultureInfo.CurrentCulture);

    /// <summary>Mallid nagu Windowsis: pikkus, nurk (miinus = alla), pikkus, …</summary>
    public static readonly (string Caption, double[] Values)[] Presets =
    {
        ("L", new double[] { 50, 90, 50 }),
        ("U", new double[] { 50, 90, 100, 90, 50 }),
        ("Z", new double[] { 50, 90, 100, -90, 50 }),
        ("Kübar", new double[] { 30, 90, 50, -90, 100, -90, 50, 90, 30 }),
    };

    public static List<FlangeRow> RowsFrom(double[] values)
    {
        var rows = new List<FlangeRow>();
        for (var i = 0; i < values.Length; i += 2)
        {
            var hasBend = i < values.Length - 1;
            rows.Add(new FlangeRow { Length = Fmt(values[i]), Angle = hasBend ? Fmt(Math.Abs(values[i + 1])) : "90", Up = !(hasBend && values[i + 1] < 0) });
        }
        return rows;
    }

    public static List<FlangeRow> RowsFrom(IList<BendFlange> flanges)
    {
        var rows = new List<FlangeRow>();
        for (var i = 0; i < flanges.Count; i++)
            rows.Add(new FlangeRow { Length = Fmt(flanges[i].Length), Angle = i < flanges.Count - 1 ? Fmt(flanges[i].BendAngle) : "90", Up = flanges[i].Up });
        return rows;
    }

    /// <summary>Excelist kleebitud tabel (äär, nurk, suund) nagu Windowsi Ctrl+V.</summary>
    public static List<FlangeRow> Paste(string text)
    {
        var flanges = BendInput.ParsePaste(text);
        if (flanges.Count < 2) throw new FormatException("Kleebitud tekstist ei leitud vähemalt kahte äärt.");
        return RowsFrom(flanges);
    }

    public static ProfileResult Compute(IList<FlangeRow> rows, bool inner, string totalText, double width, BendSetup setup, string machine, bool rolled = false, bool varyingSection = false,
        IList<int> order = null)
    {
        var outcome = new ProfileResult { Setup = setup, Width = width, Mode = inner ? DimensionMode.Inner : DimensionMode.Outer };
        try
        {
            if (rows.Count < 2) return Fail(outcome, "Sisesta vähemalt kaks äärt.");
            if (setup.Material == null || setup.Die == null || setup.Punch == null || !(setup.Thickness > 0)) return Fail(outcome, "Vali materjal, paksus ja tööriistad.");
            // Lahtrite kontroll (BendCheckForm.MarkInvalidCells).
            var unknownCount = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                var lengthText = (rows[i].Length ?? "").Trim();
                var problem = BendInput.CheckLength(lengthText);
                if (BendSolver.IsUnknown(lengthText))
                {
                    unknownCount++;
                    problem = unknownCount > 1 ? "Ainult üks äär võib olla x. Sisesta siia pikkus." : null;
                    if (outcome.UnknownRow < 0) outcome.UnknownRow = i;
                }
                if (problem != null) return Fail(outcome, "Rida " + (i + 1) + ", äär: " + problem);
                if (i < rows.Count - 1)
                {
                    var angleProblem = BendInput.CheckAngle((rows[i].Angle ?? "").Trim());
                    if (angleProblem != null) return Fail(outcome, "Rida " + (i + 1) + ", nurk: " + angleProblem);
                }
            }
            var flanges = ReadFlanges(rows, outcome);
            var validation = BendCalculator.Validate(flanges, setup);
            if (validation != null) return Fail(outcome, validation);
            var verified = Workshop.Verified;
            if (outcome.UnknownRow >= 0)
            {
                var total = 0.0;
                if (!BendInput.TryNumber(totalText ?? "", ref total) || !(total > 0))
                    return Fail(outcome, "Rida " + (outcome.UnknownRow + 1) + " on x: sisesta kogupikkus (detaili välisgabariit piki seda äärt).");
                flanges[outcome.UnknownRow].Length = BendSolver.Solve(flanges, outcome.UnknownRow, total, outcome.Mode, setup, verified);
                outcome.Solved = "x = " + F2(flanges[outcome.UnknownRow].Length) + " mm";
                outcome.Computed[outcome.UnknownRow] = F2(flanges[outcome.UnknownRow].Length);
            }
            var current = BendCalculator.Calculate(flanges, outcome.Mode, setup, verified);
            outcome.Current = current;
            outcome.Flanges = flanges;
            outcome.TableFlat = current.OuterSegments.Sum() - current.TableValues.Sum(b => b.Deduction);
            outcome.UsesVerified = current.Bends.Any(b => b.Source == BendSource.VerifiedPart || b.Source == BendSource.VerifiedRecords || b.Source == BendSource.VerifiedCorrected || b.Source == BendSource.WorkshopProfile);
            outcome.Verdict = BendCalculator.CheckMachine(current, setup, width);
            Simulate(outcome, machine, rolled, varyingSection);
            outcome.Protocol = BendProtocol.Rows(current, setup, width);
            if (outcome.Plan != null)
                foreach (var step in outcome.Plan.Steps)
                    if (step.BendIndex >= 0 && step.BendIndex < outcome.Protocol.Count)
                        outcome.Protocol[step.BendIndex].Overbend = Fmt(step.SweepAngle - step.Angle) + "° · " + (step.UsesTableSpringBack ? "BySoft" : "hinnang");
            var advisory = DxfSorter.StepImport.FlatEdgeCheck.ForProfile(current, setup).FirstOrDefault()
                ?? (outcome.Verdict.IsComplete ? null : outcome.Verdict.Notes.FirstOrDefault());
            outcome.Status = BendStatus.Decide(outcome.Verdict.CanBend, outcome.Verdict.Problems, outcome.SimState, outcome.SimNote,
                outcome.Verdict.IsComplete, advisory, outcome.SimState == SimulationState.NotRun && outcome.Plan != null && !outcome.Plan.Feasible);
        }
        catch (FormatException ex)
        {
            return Fail(outcome, ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is InvalidDataException)
        {
            return Fail(outcome, ex.Message);
        }
        return outcome;
    }

    private static ProfileResult Fail(ProfileResult outcome, string message)
    {
        outcome.Problem = message;
        outcome.Current = null;
        outcome.Status = BendStatus.NoInput(message);
        return outcome;
    }

    private static List<BendFlange> ReadFlanges(IList<FlangeRow> rows, ProfileResult outcome)
    {
        var flanges = new List<BendFlange>();
        for (var i = 0; i < rows.Count; i++)
        {
            var lengthText = (rows[i].Length ?? "").Trim();
            if (lengthText == "") throw new FormatException("Rida " + (i + 1) + ": sisesta ääre pikkus.");
            var flange = new BendFlange { Length = BendSolver.IsUnknown(lengthText) ? 1.0 : BendCalculator.ParseNumber(lengthText) };
            if (i < rows.Count - 1)
            {
                var angleText = (rows[i].Angle ?? "").Trim();
                if (angleText != "") flange.BendAngle = BendCalculator.ParseNumber(angleText);
                flange.Up = rows[i].Up;
            }
            flanges.Add(flange);
        }
        // "Sirgelt": sisestatud mõõt on projektsioon järgmise ääre suunas (viimasel real eelmise ääre suunas).
        for (var i = 0; i < flanges.Count; i++)
        {
            if (!rows[i].Straight || BendSolver.IsUnknown((rows[i].Length ?? "").Trim()) || flanges.Count < 2) continue;
            var reference = i < flanges.Count - 1 ? flanges[i].BendAngle : flanges[i - 1].BendAngle;
            var entered = flanges[i].Length;
            try { flanges[i].Length = BendSolver.FromProjection(entered, reference); }
            catch (FormatException ex) { throw new FormatException("Rida " + (i + 1) + ": " + ex.Message); }
            outcome.ProjectionNotes.Add("Rida " + (i + 1) + ": sirgelt " + Fmt(entered) + " mm, " + Fmt(reference) + "° all → äär " + F2(flanges[i].Length) + " mm");
            outcome.Computed[i] = F2(flanges[i].Length);
        }
        return flanges;
    }

    /// <summary>Kokkupõrke simulatsioon ja painete järjekord (BendCheckForm.Simulate).</summary>
    private static void Simulate(ProfileResult outcome, string machine, bool rolled, bool varyingSection, IList<int> order = null)
    {
        var current = outcome.Current;
        var setup = outcome.Setup;
        if (current.BendCount == 0) return;
        if (!PressBrakeMachine.SupportsSimulation(setup.Machine))
        {
            outcome.SimState = SimulationState.NotRun;
            outcome.SimNote = setup.Machine + " kokkupõrkemudel puudub.";
            return;
        }
        if (rolled)
        {
            outcome.SimNote = "Simulatsiooni ei tehta, kui suure raadiusega osa on jagatud sammudeks.";
            return;
        }
        if (current.BendCount > BendSimulation.MaxBends)
        {
            outcome.SimNote = "Simulatsioon: kuni " + BendSimulation.MaxBends + " painet.";
            return;
        }
        var contours = Workshop.ContoursFor(machine) ?? BendTools.LoadDefault(Workshop.Folder);
        outcome.Contours = contours;
        if (contours.FindDie(setup.Die.Name) == null || contours.FindPunch(setup.Punch.Name) == null)
        {
            outcome.SimNote = "Simulatsioon: selle tööriista kontuuri ei ole andmetes.";
            return;
        }
        outcome.Tools = contours.ToolSet(setup.Die, setup.Punch);
        // 1.17.0: kasutaja määratud järjekord kontrollitakse samamoodi; automaatset siis ei otsita.
        var own = order != null && order.Count == current.BendCount && order.Distinct().Count() == order.Count
            && order.All(i => i >= 0 && i < current.BendCount) ? order : null;
        outcome.OwnOrder = own != null;
        outcome.Plan = own == null ? BendSimulation.FindOrder(current, outcome.Tools) : BendSimulation.CheckOrder(current, outcome.Tools, own);
        var plan = outcome.Plan;
        var tools = outcome.Tools;
        var nativePackage = Workshop.Xpert320Data != null && ReferenceEquals(Workshop.DataFor(machine), Workshop.Xpert320Data);
        var needsMachineCheck = !tools.PunchContourMatches || nativePackage;
        if (plan.Feasible)
        {
            var moves = new List<string>();
            if (plan.Flips > 0) moves.Add(plan.Flips + " ümberpööramist");
            if (plan.Turns > 0) moves.Add(plan.Turns + " otsa vahetust");
            outcome.SimOrder = (own == null ? "Painutusjärjekord: " : "Sinu järjekord: ") + string.Join(" → ", plan.Order.Select(b => "P" + (b + 1))) + (moves.Count > 0 ? " (" + string.Join(", ", moves) + ")" : "") + (varyingSection ? " · kontrollitud ühel ristlõikel" : "");
            outcome.SimState = needsMachineCheck ? SimulationState.NotRun : SimulationState.Feasible;
            outcome.SimNote = !tools.PunchContourMatches ? "Templi " + setup.Punch.Name.Trim() + " kontuur ja raadius ei klapi. Kokkupõrge vajab pingi kontrolli."
                : nativePackage ? "BySofti ristlõike mudel: Y/R/Z telgede asendid ja tööjärjekord vajavad pingi kontrolli."
                : "";
        }
        else if (BendSimulation.RestsOnAssumptions(plan))
        {
            var punchData = !tools.PunchContourMatches && plan.Failures.Any(f => f.Element == SimElement.Punch);
            outcome.SimOrder = punchData ? "Simulatsioon: templiga kokkupõrget ei saa kontrollida — templi " + setup.Punch.Name.Trim() +
                " kontuur tööriistaandmetes ei vasta selle raadiusele. Kontrolli pingis." : "Simulatsioon: " + plan.Message;
            outcome.SimState = SimulationState.NotRun;
            outcome.SimNote = punchData ? "Templi " + setup.Punch.Name.Trim() + " kontuur tööriistaandmetes ei vasta templi raadiusele: templiga kokkupõrget ei saa kontrollida. Kontrolli pingis."
                : needsMachineCheck ? "Masinafaili ristlõike järgi on võimalik takistus. Võrdle asendit BySoftis." : "Simulatsioon peatus oletusliku tala, laua või tagapiirde mõõdu juures.";
        }
        else
        {
            outcome.SimOrder = (own == null ? "Simulatsioon: " : "Sinu järjekord ei sobi: ") + plan.Message;
            outcome.SimState = SimulationState.Infeasible;
            outcome.SimNote = plan.Message;
        }
    }

    // ---- Vaated ----

    public static MeshData Mesh(FlatResult current, double width, IList<double> angles = null)
    {
        if (current == null) return new MeshData();
        var quads = BendGeometry.BuildMesh(BendGeometry.BuildProfile(current, angles), width);
        var points = new List<float>();
        var triangles = new List<int>();
        foreach (var quad in quads)
        {
            var start = points.Count / 3;
            foreach (var corner in quad.Corners)
            {
                points.Add((float)corner.X);
                points.Add((float)corner.Y);
                points.Add((float)corner.Z);
            }
            triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }
        return new MeshData { P = points.ToArray(), T = triangles.ToArray() };
    }

    /// <summary>Simulatsioon 3D-vaatesse: iga paine eraldi sammuna, nurk kasvab nullist (nagu joonise režiimis).</summary>
    public static List<SimStep> Steps(ProfileResult outcome, int framesPerBend)
    {
        var steps = new List<SimStep>();
        var current = outcome?.Current;
        if (current == null || current.BendCount == 0) return steps;
        var order = outcome.Plan?.Order?.Length == current.BendCount ? outcome.Plan.Order.ToList() : Enumerable.Range(0, current.BendCount).ToList();
        var done = new double[current.BendCount];
        for (var s = 0; s < order.Count; s++)
        {
            var bend = order[s];
            var step = new SimStep { Label = "P" + (bend + 1) + " " + (current.Ups[bend] ? "üles" : "alla") + " · " + Fmt(current.Angles[bend]) + "°", Angle = current.Angles[bend] };
            for (var k = 0; k <= framesPerBend; k++)
            {
                var angles = (double[])done.Clone();
                angles[bend] = current.Angles[bend] * k / framesPerBend;
                step.Frames.Add(Mesh(current, outcome.Width, angles));
            }
            done[bend] = current.Angles[bend];
            steps.Add(step);
        }
        return steps;
    }

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Lahtilaotus: lõikekontuur (PL × painde pikkus), paindejooned ja mõõdud.</summary>
    public static string FlatSvg(FlatResult current, double width)
    {
        if (current == null) return "";
        var length = current.FlatLength;
        // Pikk painde pikkus joonistatakse lühendatult (mõõt on sildil), et paindejooned ja sildid jääksid loetavaks.
        var shown = Math.Min(width, Math.Max(length * 0.45, 40));
        var shortened = shown < width - 0.01;
        var pad = Math.Max(length, shown) * 0.12;
        var font = pad * 0.28;
        var sb = new StringBuilder();
        sb.Append($"<svg class=\"flat-svg\" viewBox=\"{N(-pad)} {N(-pad * 1.6)} {N(length + 2 * pad)} {N(shown + pad * 2.8)}\" preserveAspectRatio=\"xMidYMid meet\">");
        var stroke = N(Math.Max(length, shown) / 500);
        sb.Append($"<rect x=\"0\" y=\"0\" width=\"{N(length)}\" height=\"{N(shown)}\" fill=\"#eef5fb\" stroke=\"#0f2a44\" stroke-width=\"{stroke}\"/>");
        if (shortened)
        {
            var y = shown / 2;
            var z = shown / 14;
            sb.Append($"<polyline points=\"{N(-pad * 0.3)},{N(y - z)} {N(length * 0.25)},{N(y - z)} {N(length * 0.28)},{N(y + z)} {N(length + pad * 0.3)},{N(y + z)}\" fill=\"none\" stroke=\"#8693a0\" stroke-width=\"{stroke}\"/>");
        }
        for (var i = 0; i < current.BendLines.Length; i++)
        {
            var x = current.BendLines[i];
            var up = i < current.Ups.Length && current.Ups[i];
            sb.Append($"<line x1=\"{N(x)}\" y1=\"0\" x2=\"{N(x)}\" y2=\"{N(shown)}\" stroke=\"{(up ? "#0e7490" : "#b45309")}\" stroke-width=\"{stroke}\" stroke-dasharray=\"{N(shown / 25)} {N(shown / 40)}\"/>");
            var label = "P" + (i + 1) + " " + (up ? "↑" : "↓") + " " + Fmt(i < current.Angles.Length ? current.Angles[i] : 90) + "°";
            var row = i % 2 == 0 ? -pad * 0.35 : -pad * 0.35 - font * 1.3;
            sb.Append($"<text x=\"{N(x)}\" y=\"{N(row)}\" font-size=\"{N(font)}\" text-anchor=\"middle\" fill=\"{(up ? "#0e7490" : "#b45309")}\">{label}</text>");
            sb.Append($"<text x=\"{N(x)}\" y=\"{N(shown + font * 1.2)}\" font-size=\"{N(font * 0.85)}\" text-anchor=\"middle\" fill=\"#5b6876\">{F2(x)}</text>");
        }
        sb.Append($"<text x=\"{N(length / 2)}\" y=\"{N(shown + pad * 1.05)}\" font-size=\"{N(font * 1.2)}\" text-anchor=\"middle\" fill=\"#1d2733\">PL {F2(length)} × {Fmt(width)} mm{(shortened ? " (laius joonisel lühendatud)" : "")}</text>");
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Külgvaade: ristlõige (mõlemad pinnad), äärte ja painete numbrid.</summary>
    public static string SideSvg(FlatResult current)
    {
        if (current == null) return "";
        var profile = BendGeometry.BuildProfile(current);
        var all = profile.FaceA.Concat(profile.FaceB).ToList();
        if (all.Count < 2) return "";
        var minX = all.Min(p => p.X); var maxX = all.Max(p => p.X); var minY = all.Min(p => p.Y); var maxY = all.Max(p => p.Y);
        var size = Math.Max(maxX - minX, maxY - minY);
        var pad = size * 0.1 + 5;
        var sb = new StringBuilder();
        sb.Append($"<svg class=\"flat-svg\" viewBox=\"{N(minX - pad)} {N(-maxY - pad)} {N(maxX - minX + 2 * pad)} {N(maxY - minY + 2 * pad)}\" preserveAspectRatio=\"xMidYMid meet\">");
        var points = profile.FaceA.Concat(Enumerable.Reverse(profile.FaceB)).Select(p => N(p.X) + "," + N(-p.Y));
        sb.Append($"<polygon points=\"{string.Join(" ", points)}\" fill=\"#cfe3ee\" stroke=\"#0f2a44\" stroke-width=\"{N(size / 400 + 0.2)}\"/>");
        for (var i = 0; i + 1 < profile.FaceA.Count; i++)
        {
            var flange = profile.SegmentFlange[i];
            if (flange < 0) continue;
            var a = profile.FaceA[i]; var b = profile.FaceA[i + 1];
            if (Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) < size * 0.05) continue;
            var text = Fmt(current.OuterSegments[flange]);
            sb.Append($"<text x=\"{N((a.X + b.X) / 2)}\" y=\"{N(-(a.Y + b.Y) / 2 - size * 0.025)}\" font-size=\"{N(size * 0.045)}\" text-anchor=\"middle\" fill=\"#0e7490\">{text}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>1.18.0 (kasutaja 23.12.2026: "painde järjekord võiks kuvada kõrval ka seda pilti et mida muudad"): detaili külgvaade
    /// pärast järjekorra sammu position – varasemad painded on tehtud, hilisemad veel sirged. Iga painde juures on sammu number,
    /// vaadatav paine on oranž. Detail lebab oma pikimal äärel (sama pilt mis Windowsi järjekorra akna 3D-s, külje pealt).</summary>
    public static string OrderSvg(FlatResult current, int[] order, int position)
    {
        if (current == null || order == null || order.Length == 0 || current.BendCount == 0) return "";
        position = Math.Clamp(position, 0, order.Length - 1);
        var longest = Array.IndexOf(current.OuterSegments, current.OuterSegments.Max());
        var profile = BendGeometry.LevelProfileOn(BendGeometry.BuildProfile(current, BendOrdering.StageAngles(current.Angles, order, position, 1)), longest);
        var all = profile.FaceA.Concat(profile.FaceB).ToList();
        if (all.Count < 2) return "";
        var minX = all.Min(p => p.X); var maxX = all.Max(p => p.X); var minY = all.Min(p => p.Y); var maxY = all.Max(p => p.Y);
        var size = Math.Max(maxX - minX, maxY - minY);
        var mark = size * 0.05 + 1;
        var pad = mark * 3.4;
        var sb = new StringBuilder();
        sb.Append($"<svg class=\"order-svg\" viewBox=\"{N(minX - pad)} {N(-maxY - pad)} {N(maxX - minX + 2 * pad)} {N(maxY - minY + 2 * pad)}\" preserveAspectRatio=\"xMidYMid meet\" role=\"img\" aria-label=\"Detail pärast valitud sammu\">");
        var points = profile.FaceA.Concat(Enumerable.Reverse(profile.FaceB)).Select(p => N(p.X) + "," + N(-p.Y));
        sb.Append($"<polygon points=\"{string.Join(" ", points)}\" fill=\"#cfe3ee\" stroke=\"#0f2a44\" stroke-width=\"{N(size / 300 + 0.25)}\" stroke-linejoin=\"round\"/>");
        var centreX = all.Average(p => p.X); var centreY = all.Average(p => p.Y);
        for (var step = 0; step < order.Length; step++)
        {
            var bend = order[step];
            var first = profile.SegmentBend.IndexOf(bend); var last = profile.SegmentBend.LastIndexOf(bend);
            if (first < 0) continue;
            var picked = step == position; var made = step < position;
            var colour = picked ? "#ce5c00" : made ? "#007080" : "#7b8794";
            // Painde tsoon mõlemal pinnal (vaadataval paindel jämedalt).
            var zone = string.Join(" ", Enumerable.Range(first, last - first + 2).Select(k => N(profile.FaceA[k].X) + "," + N(-profile.FaceA[k].Y))
                .Concat(Enumerable.Range(first, last - first + 2).Reverse().Select(k => N(profile.FaceB[k].X) + "," + N(-profile.FaceB[k].Y))));
            sb.Append($"<polygon points=\"{zone}\" fill=\"{colour}\" stroke=\"{colour}\" stroke-width=\"{N(picked ? size / 110 + 0.5 : size / 300 + 0.25)}\" stroke-linejoin=\"round\"/>");
            // Sammu number ringis, detaili keskelt eemale nihutatud.
            var cx = (profile.FaceA[first].X + profile.FaceA[last + 1].X + profile.FaceB[first].X + profile.FaceB[last + 1].X) / 4;
            var cy = (profile.FaceA[first].Y + profile.FaceA[last + 1].Y + profile.FaceB[first].Y + profile.FaceB[last + 1].Y) / 4;
            var awayX = cx - centreX; var awayY = cy - centreY;
            var away = Math.Sqrt(awayX * awayX + awayY * awayY);
            if (away < size * 0.02) { awayX = 0; awayY = 1; away = 1; }
            // Sirgel (tegemata) lõigul läheks nihe piki lehte: seal number lehe kohale.
            if (Math.Abs(awayY) / away < 0.35) { awayX = 0; awayY = current.Ups == null || bend >= current.Ups.Length || current.Ups[bend] ? -1 : 1; away = 1; }
            var tx = cx + awayX / away * mark * 2.1; var ty = cy + awayY / away * mark * 2.1;
            sb.Append($"<circle cx=\"{N(tx)}\" cy=\"{N(-ty)}\" r=\"{N(mark * 1.25)}\" fill=\"{(picked ? colour : "#ffffff")}\" stroke=\"{colour}\" stroke-width=\"{N(size / 260 + 0.3)}\"/>");
            sb.Append($"<text x=\"{N(tx)}\" y=\"{N(-ty + mark * 0.52)}\" font-size=\"{N(mark * 1.5)}\" font-weight=\"600\" text-anchor=\"middle\" fill=\"{(picked ? "#ffffff" : colour)}\">{step + 1}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Kokkupõrke simulatsiooni kaader (detail, tempel, matriits, laud, tala, tagapiire) SVG-na.</summary>
    public static string SimFrameSvg(ProfileResult outcome, int stepIndex, double fraction)
    {
        if (outcome?.Current == null || outcome.Tools == null || outcome.Plan == null || (outcome.Plan.Steps.Count == 0 && outcome.Plan.Failures.Count == 0)) return "";
        SimulationFrame frame;
        try
        {
            frame = stepIndex >= outcome.Plan.Steps.Count && outcome.Plan.Failures.Count > 0
                ? BendSimulation.FrameAtFailure(outcome.Current, outcome.Tools, outcome.Plan, outcome.Plan.Failures[0])
                : BendSimulation.Frame(outcome.Current, outcome.Tools, outcome.Plan, Math.Min(stepIndex, outcome.Plan.Steps.Count - 1), fraction);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IndexOutOfRangeException) { return ""; }
        var shapes = new List<(SimPoint[] Points, string Fill, string Stroke)>
        {
            (frame.Table, "#e5e7eb", "#6b7280"), (frame.DieAdapter, "#d1d5db", "#6b7280"), (frame.Die, "#9ca3af", "#374151"),
            (frame.Ram, "#e5e7eb", "#6b7280"), (frame.Punch, "#9ca3af", "#374151"), (frame.BackGauge, "#fde68a", "#92400e"),
            (frame.Part, frame.Collision ? "#fecaca" : "#7dd3fc", frame.Collision ? "#b91c1c" : "#075985"),
        };
        var visible = shapes.Where(s => s.Points != null && s.Points.Length > 1).ToList();
        var focus = frame.Part ?? visible.SelectMany(s => s.Points).ToArray();
        var minX = focus.Min(p => p.X); var maxX = focus.Max(p => p.X); var minY = focus.Min(p => p.Y); var maxY = focus.Max(p => p.Y);
        var size = Math.Max(Math.Max(maxX - minX, maxY - minY), 60);
        var cx = (minX + maxX) / 2; var cy = (minY + maxY) / 2;
        var half = size * 0.75;
        var sb = new StringBuilder();
        sb.Append($"<svg class=\"flat-svg\" viewBox=\"{N(cx - half)} {N(-(cy + half))} {N(2 * half)} {N(2 * half)}\" preserveAspectRatio=\"xMidYMid meet\">");
        foreach (var shape in visible)
        {
            var pts = string.Join(" ", shape.Points.Select(p => N(p.X) + "," + N(-p.Y)));
            sb.Append($"<polygon points=\"{pts}\" fill=\"{shape.Fill}\" stroke=\"{shape.Stroke}\" stroke-width=\"{N(size / 500 + 0.15)}\"/>");
        }
        if (frame.GaugeAxis.HasValue)
            sb.Append($"<line x1=\"{N(frame.GaugeAxis.Value)}\" y1=\"{N(-(cy + half))}\" x2=\"{N(frame.GaugeAxis.Value)}\" y2=\"{N(-(cy - half))}\" stroke=\"#92400e\" stroke-dasharray=\"4 3\" stroke-width=\"{N(size / 600 + 0.1)}\"/>");
        sb.Append("</svg>");
        return sb.ToString();
    }

    public static string StepText(ProfileResult outcome, int stepIndex)
    {
        if (outcome?.Plan == null || stepIndex < 0) return "";
        if (stepIndex >= outcome.Plan.Steps.Count) return outcome.Plan.Failures.Count > 0 ? "Ei saa painutada: " + outcome.Plan.Failures[0].Text : "";
        var step = outcome.Plan.Steps[stepIndex];
        var parts = new List<string> { "Samm " + (stepIndex + 1) + "/" + outcome.Plan.Steps.Count + ": P" + (step.BendIndex + 1) + " " + Fmt(step.Angle) + "°" };
        if (step.FlipNeeded) parts.Add("pööra detail ümber");
        if (step.TurnNeeded) parts.Add("vaheta otsad");
        if (step.GaugeDistance > 0) parts.Add("tagapiire " + Fmt(step.GaugeDistance) + " mm");
        return string.Join(" · ", parts);
    }

    // ---- Failid ----

    public static (string Name, byte[] Data) ExportDxf(ProfileResult outcome, string name, bool markings)
    {
        var folder = WebApp.NewFolder("profile-out");
        var file = FlatPatternExport.Export(outcome.Current, outcome.Width, folder, BendWork.SafeName(name), outcome.Setup.Thickness, markings);
        return (Path.GetFileName(file), File.ReadAllBytes(file));
    }

    /// <summary>Kinnitatud tulemus (BendCheckForm.AddVerified) → kinnitatud.csv ühises andmebaasis.</summary>
    public static async Task<List<string>> VerifyAsync(ProfileResult outcome, double flatLength, string who, string note)
    {
        var setup = outcome.Setup;
        var flanges = outcome.Flanges;
        var record = new VerifiedRecord
        {
            Date = DateTime.Today, Material = setup.Material.Name, Thickness = setup.Thickness,
            DieWidth = setup.Die.OpeningWidth, DieRadius = setup.Die.OpeningRadius, PunchRadius = setup.Punch.Radius,
            DieName = setup.Die.Name, PunchName = setup.Punch.Name, Mode = outcome.Mode, Segments = flanges.Select(f => f.Length).ToArray(),
            Angles = Enumerable.Range(0, flanges.Count - 1).Select(i => (flanges[i].Up ? 1 : -1) * flanges[i].BendAngle).ToArray(),
            FlatLength = flatLength, Who = who ?? "", Note = note ?? "", Machine = setup.Machine ?? "",
        };
        VerifiedBends.Append(Path.Combine(UserData.Folder, VerifiedBends.FileName), record);
        return await UserData.SaveAsync();
    }
}

/// <summary>Painutuse lehe viimane seadistus (andmebaasi lehe "Lisa rida" eeltäitmiseks, nagu Windowsis).</summary>
public static class BendPage
{
    public static BendSetup LastSetup;
}

/// <summary>Karbi/kandiku ristlõige (PL1 või PL2): äär A, põhi, äär B ja kaks painet (+ üles, − alla, 0 sirge).</summary>
public sealed class TraySection
{
    public string A { get; set; } = "30";
    public string Base { get; set; } = "200";
    public string B { get; set; } = "30";
    public string AngleA { get; set; } = "90";
    public string AngleB { get; set; } = "90";
}

/// <summary>Karp DXF-laotusest ja PDF-i painutusjoonisest (BendCheckForm.Paired): lõikekontuur DXF-ist, painded ja raadius PDF-ist.</summary>
public sealed class PairedTray
{
    public PairedTrayBlank Blank;
    public DxfSorter.Import.PairedBendPdf Sheet;
    public DxfSorter.StepImport.FlatPattern Original;
    public double TargetRadius => (Sheet.X.Radius + Sheet.Y.Radius) / 2;
}

public sealed class TrayResult
{
    public FlatResult Primary;
    public FlatResult Cross;
    public DxfSorter.StepImport.FlatPattern Pattern;
    public PairedFlatDrawing Drawing;
    public string Problem;
    public List<string> Problems = new();
    public List<string> Notes = new();
    public BendSetup Setup;
}

/// <summary>Karp (Windowsi BendCheckForm.Tray): kaks ristlõiget, 3D-võrk, karbi laotus DXF-ist nurgavabastustega ja pingi kontroll.</summary>
public static class TrayWork
{
    private static string Fmt(double value) => BendWork.Fmt(value);

    public static (TraySection Primary, TraySection Cross) Template() =>
        (new TraySection { A = "30", Base = "200", B = "30" }, new TraySection { A = "30", Base = "150", B = "30" });

    public static (TraySection Primary, TraySection Cross) FromProfile(FlatDxfProfile profile, BendSetup setup)
    {
        TraySection Make(double[] strips)
        {
            var rows = ImportWork.FromFlatProfile(new[] { strips }, setup);
            return new TraySection { A = rows[0].ToString("0.####", CultureInfo.CurrentCulture), Base = rows[1].ToString("0.####", CultureInfo.CurrentCulture), B = rows[2].ToString("0.####", CultureInfo.CurrentCulture) };
        }
        return (Make(profile.StripWidths), Make(profile.CrossStripWidths));
    }

    private static (List<BendFlange> Flanges, double[] Turns) Read(TraySection section, string label)
    {
        double Number(string text, string caption)
        {
            var value = 0.0;
            if (!BendInput.TryNumber(text ?? "", ref value)) throw new FormatException(label + " · " + caption + " vajab arvulist väärtust.");
            return value;
        }
        var a = Number(section.A, "Äär A");
        var b = Number(section.Base, "Põhi");
        var c = Number(section.B, "Äär B");
        var turns = new[] { Number(section.AngleA, "Paine A"), Number(section.AngleB, "Paine B") };
        foreach (var turn in turns)
            if (turn != 0 && (Math.Abs(turn) < 1 || Math.Abs(turn) > 179)) throw new FormatException("Paine peab olema 0° või vahemikus 1…179° üles või alla.");
        var flanges = new List<BendFlange>
        {
            new() { Length = a, BendAngle = Math.Max(1, Math.Abs(turns[0])), Up = turns[0] >= 0 },
            new() { Length = b, BendAngle = Math.Max(1, Math.Abs(turns[1])), Up = turns[1] >= 0 },
            new() { Length = c },
        };
        return (flanges, turns);
    }

    private static FlatResult Calculate(TraySection section, string label, BendSetup setup, PairedTray paired = null, bool firstAxis = true)
    {
        var (flanges, turns) = Read(section, label);
        var issue = BendCalculator.Validate(flanges, setup);
        if (issue != null) throw new FormatException(issue);
        var result = BendCalculator.Calculate(flanges, DimensionMode.Outer, setup, Workshop.Verified);
        if (paired != null)
        {
            // PDF-i raadius vs tööriistade raadius: ääred kohandatakse, et painutatud gabariit jääks samaks.
            var axis = firstAxis ? paired.Sheet.X : paired.Sheet.Y;
            var nominal = flanges.Select(f => f.Length).ToArray();
            var actual = PairedTrayBlank.ToolAdjustedLengths(nominal, turns.Select(Math.Abs).ToArray(), axis.Radius, result.BendRadii);
            if (!actual.SequenceEqual(nominal))
            {
                for (var i = 0; i < actual.Length; i++) flanges[i].Length = actual[i];
                result = BendCalculator.Calculate(flanges, DimensionMode.Outer, setup, Workshop.Verified);
            }
        }
        for (var n = 0; n < turns.Length; n++)
        {
            if (turns[n] != 0) continue;
            result.FlatLength += result.Bends[n].Deduction;
            result.Angles[n] = 0;
        }
        return result;
    }

    public static TrayResult Compute(TraySection primary, TraySection cross, FlatDxfProfile source, BendSetup setup, PairedTray paired = null)
    {
        var outcome = new TrayResult { Setup = setup };
        try
        {
            if (setup.Material == null || setup.Die == null || setup.Punch == null || !(setup.Thickness > 0)) throw new FormatException("Vali materjal, paksus ja tööriistad.");
            outcome.Primary = Calculate(primary, "PL1", setup, paired, true);
            outcome.Cross = Calculate(cross, "PL2", setup, paired, false);
            outcome.Notes.AddRange(outcome.Primary.Warnings.Concat(outcome.Cross.Warnings).Distinct());
            var anyStraight = outcome.Primary.Angles.Concat(outcome.Cross.Angles).Any(angle => angle == 0);
            if (paired != null)
            {
                if (anyStraight)
                    outcome.Notes.Add("Selle DXF-i nurgavabastused on nelja paindega karbile. Sirge külje korral eksporti ei pakuta.");
                else
                {
                    try
                    {
                        outcome.Drawing = paired.Blank.Resize(paired.Sheet.X.Marks, paired.Sheet.Y.Marks, outcome.Primary, outcome.Cross);
                        outcome.Pattern = outcome.Drawing?.Pattern;
                    }
                    catch (InvalidDataException ex)
                    {
                        outcome.Notes.Add(ex.Message);
                    }
                }
            }
            else if (source == null)
                outcome.Notes.Add("Karbi DXF-i salvestamiseks ava nurgavabastustega algne DXF-laotus.");
            else if (anyStraight)
                outcome.Notes.Add("Selle DXF-i nurgavabastused on nelja paindega karbile. Sirge külje korral eksporti ei pakuta.");
            else
            {
                try
                {
                    outcome.Drawing = source.ResizeNativeTray(outcome.Primary, outcome.Cross);
                    outcome.Pattern = outcome.Drawing?.Pattern ?? source.ResizeTrayPattern(outcome.Primary, outcome.Cross);
                }
                catch (InvalidDataException ex)
                {
                    outcome.Notes.Add(ex.Message);
                }
            }
            var limitPattern = outcome.Pattern ?? paired?.Original;
            foreach (var section in new[] { outcome.Primary, outcome.Cross })
            {
                if (!section.Angles.Any(angle => angle > 0)) continue;
                var first = ReferenceEquals(section, outcome.Primary);
                var other = first ? outcome.Cross : outcome.Primary;
                var length = other.OuterSegments[1];
                if (limitPattern != null)
                    length = (first ? limitPattern.BendLines.Take(2) : limitPattern.BendLines.Skip(2)).Max(line => line.Length);
                var verdict = BendCalculator.CheckMachine(section, setup, length);
                if (paired != null)
                {
                    // Matriitsi tugi: lühike äär peab ulatuma üle matriitsi õla (BendCheckForm.CheckTrayLimits checkSupport).
                    for (var bend = 0; bend < section.BendCount; bend++)
                    {
                        if (section.Angles[bend] <= 0) continue;
                        var required = BendSimulation.MinimumSupportedFlange(setup.Die.OpeningWidth, setup.Die.OpeningRadius, setup.Die.OpeningAngle, section.Angles[bend]);
                        var support = Math.Min(section.OuterSegments[bend], section.OuterSegments[bend + 1]);
                        if (support < required)
                        {
                            verdict.CanBend = false;
                            verdict.Problems.Add((first ? "PL1" : "PL2") + " paine " + (bend + 1) + " · äär " + Fmt(support) + " mm, matriitsi jaoks vaja vähemalt " + Fmt(required) + " mm.");
                        }
                    }
                }
                outcome.Problems.AddRange(verdict.Problems);
                outcome.Notes.AddRange(verdict.Notes);
            }
            outcome.Problems = outcome.Problems.Distinct().ToList();
            outcome.Notes = outcome.Notes.Distinct().ToList();
        }
        catch (FormatException ex)
        {
            outcome.Problem = ex.Message;
            outcome.Primary = null;
            outcome.Cross = null;
        }
        return outcome;
    }

    /// <summary>DXF + PDF karp (BendCheckForm.OpenPairedTray): ääred PDF-i painutatud gabariidist, nurgad PDF-ist.</summary>
    public static (TraySection Primary, TraySection Cross, PairedTray Paired, string Note, string Material) OpenPaired(string dxf, string pdf)
    {
        var blank = PairedTrayBlank.Load(dxf);
        var sheet = DxfSorter.Import.PairedBendPdf.Load(pdf, blank.Width, blank.Height);
        var paired = new PairedTray { Blank = blank, Sheet = sheet, Original = blank.Original(sheet.X.Marks, sheet.Y.Marks, sheet.Thickness) };
        var primary = PairedTrayBlank.FoldedLengths(blank.Width, sheet.X.Marks, sheet.X.FinishedWidth, sheet.X.Angles[0], sheet.X.Radius, sheet.Thickness);
        var cross = PairedTrayBlank.FoldedLengths(blank.Height, sheet.Y.Marks, sheet.Y.FinishedWidth, sheet.Y.Angles[0], sheet.Y.Radius, sheet.Thickness);
        string L(double v) => v.ToString("0.####", CultureInfo.CurrentCulture);
        var first = new TraySection { A = L(primary[0]), Base = L(primary[1]), B = L(primary[2]), AngleA = Fmt(sheet.X.Angles[0]), AngleB = Fmt(sheet.X.Angles[1]) };
        var second = new TraySection { A = L(cross[0]), Base = L(cross[1]), B = L(cross[2]), AngleA = Fmt(sheet.Y.Angles[0]), AngleB = Fmt(sheet.Y.Angles[1]) };
        var note = "DXF + PDF · " + Fmt(blank.Width) + " × " + Fmt(blank.Height) + " mm · 4 painet. PDF-i painutatud gabariit " + Fmt(sheet.X.FinishedWidth) + " × " + Fmt(sheet.Y.FinishedWidth) +
                   " mm, PDF-i R " + Fmt(paired.TargetRadius) + " mm. Välismõõdud PDF-i raadiusega.";
        return (first, second, paired, note, sheet.Material);
    }

    public static MeshData Mesh(TrayResult outcome)
    {
        if (outcome?.Primary == null) return new MeshData();
        var quads = BendGeometry.BuildTrayMesh(outcome.Primary, outcome.Cross);
        var points = new List<float>();
        var triangles = new List<int>();
        foreach (var quad in quads)
        {
            var start = points.Count / 3;
            foreach (var corner in quad.Corners)
            {
                points.Add((float)corner.X);
                points.Add((float)corner.Y);
                points.Add((float)corner.Z);
            }
            triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }
        return new MeshData { P = points.ToArray(), T = triangles.ToArray() };
    }

    public static (string Name, byte[] Data) Export(TrayResult outcome, string name, bool markings)
    {
        var folder = WebApp.NewFolder("tray-out");
        var file = outcome.Drawing != null ? outcome.Drawing.Export(folder, BendWork.SafeName(name), markings)
            : DxfSorter.StepImport.StepFlatExport.Export(outcome.Pattern, folder, BendWork.SafeName(name), markings);
        return (Path.GetFileName(file), File.ReadAllBytes(file));
    }
}
