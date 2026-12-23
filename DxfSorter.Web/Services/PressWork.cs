using DxfSorter.Bending;
using DxfSorter.StepImport;

namespace DxfSorter.Web.Services;

/// <summary>„DXF + Pink“ veebis (nagu Windowsi BendCheckForm.Press): lõike-DXF ja pingi programm (.bpx) samast arvutusest.
/// Xpert 320: lahtilaotus pindadeks (<see cref="BpxExport.Write"/>). Xpert 150: profiili lõik (<see cref="BpxExport.WriteProfile"/>) —
/// mõõtudest/joonistatud profiilist või lahtilaotusest, kui painded on paralleelsed ja üle detaili.
/// Materjal, tööriistad ja pink lähevad faili pingi nimedega (<see cref="BpxExport.SettingsFor"/>).</summary>
public static class PressWork
{
    public sealed class Output
    {
        public List<(string Name, byte[] Data)> Files { get; } = new();
        public List<string> Notes { get; } = new();
        public string Summary = "";
    }

    /// <summary>Kas selle pingi jaoks oskab Lehemeister programmi teha (Xpert 320, Xpert 150).</summary>
    public static bool Supported(string machine) => BpxExport.ProgramMachine(machine) != null;

    /// <param name="pattern">Tegelik lahtilaotus (STEP, joonis); null = ristkülik mõõtudest.</param>
    /// <param name="stepBends">Lahtilaotuse painded (koos mahaarvamisega); null mõõtudest profiilil.</param>
    /// <param name="profile">Mõõtudest/joonistatud profiili arvutus (Xpert 150 eelistab seda); võib olla null.</param>
    /// <param name="width">Painde pikkus mõõtudest profiilil.</param>
    public static Output Export(string machine, BendSetup setup, string name, bool markings,
        FlatPattern pattern, IList<StepBendInfo> stepBends, FlatResult profile, double width,
        IList<int> order = null, IList<int> tableToModel = null)
    {
        if (!Supported(machine)) throw new NotSupportedException("Pingi programmi teeb Lehemeister Xpert 320 ja Xpert 150 jaoks: vali pink.");
        if (setup?.Material == null || setup.Die == null || setup.Punch == null) throw new InvalidOperationException("Vali materjal, matriits ja tempel.");
        var small = string.Equals(machine, PressBrakeMachine.Xpert150Name, StringComparison.OrdinalIgnoreCase);
        var safe = BendWork.SafeName(name);
        var settings = BpxExport.SettingsFor(machine, setup, safe);
        var output = new Output();
        output.Notes.AddRange(settings.Notes);

        List<BpxBend> bends;
        var fromPattern = pattern != null && pattern.Contours.Count > 0;
        if (fromPattern)
        {
            if (stepBends == null || stepBends.Count == 0) throw new InvalidOperationException("Lahtilaotusel ei ole painete andmeid.");
            bends = stepBends.Select(b => new BpxBend { BendIndex = b.Index, Angle = b.Angle, Up = b.Up, Deduction = b.Deduction, Tons = b.RequiredTons }).ToList();
        }
        else if (profile != null)
        {
            var made = BpxExport.ProfilePattern(profile, width);
            pattern = made.Pattern;
            bends = made.Bends;
        }
        else throw new InvalidOperationException("Arvutus puudub.");

        // Xpert 150 profiil: mõõtudest arvutus, muidu lahtilaotusest (paralleelsed painded üle detaili).
        double[] sides = null, angles = null;
        int[] profileIndices = null;
        double length = 0;
        if (small)
        {
            if (profile != null)
            {
                var p = BpxExport.ProfileFrom(profile);
                sides = p.Sides; angles = p.Angles;
                length = fromPattern ? stepBends.Select(b => b.Length).DefaultIfEmpty(0).Max() : width;
            }
            else
            {
                var p = BpxExport.ProfileFromPattern(pattern, bends)
                    ?? throw new NotSupportedException("Xpert 150 programm tehakse profiilist: selle detaili painded ei ole paralleelsed üle detaili. Vali pingiks Xpert 320.");
                sides = p.Sides; angles = p.Angles; length = p.Length;
                profileIndices = p.Indices;
                if (!string.IsNullOrEmpty(p.Note)) output.Notes.Add(p.Note);
            }
        }
        else
        {
            BpxExport.Split(pattern, bends);
        }

        // 1.17.0 (kasutaja 23.12.2026): kasutaja määratud painete järjekord läheb pingi programmi. order = nähtavad paindenumbrid:
        // profiilil tabeli paine, lahtilaotusel stepBends'i koht. Ilma selleta jääb programmi järjekord nagu enne.
        IList<int> own = null;
        if (order != null)
        {
            if (profile != null)
            {
                if (small || !fromPattern) own = order;
                else if (tableToModel != null && order.All(i => i >= 0 && i < tableToModel.Count)) own = order.Select(i => tableToModel[i]).ToList();
            }
            else if (order.All(i => i >= 0 && i < stepBends.Count))
            {
                var wanted = order.Select(i => stepBends[i].Index).ToList();
                if (!small) own = wanted;
                else if (profileIndices != null)
                {
                    var places = wanted.Select(b => Array.IndexOf(profileIndices, b)).ToList();
                    if (places.All(p => p >= 0)) own = places;
                }
            }
            if (own == null) output.Notes.Add("Sinu painete järjekorda ei saanud selle detaili pingi programmi kanda: programmis on tavaline järjekord.");
        }
        settings.BendOrder = own;

        var folder = WebApp.NewFolder("press-out");
        var dxf = fromPattern
            ? StepFlatExport.Export(pattern, folder, safe, markings)
            : FlatPatternExport.Export(profile, width, folder, safe, setup.Thickness, markings);
        var program = Path.ChangeExtension(dxf, ".bpx");
        if (small)
        {
            BpxExport.WriteProfile(program, sides, angles, length, settings);
            output.Summary = "profiil " + string.Join(" / ", sides.Select(x => BendWork.Fmt(Math.Round(x, 2)))) + " mm";
        }
        else
        {
            var part = BpxExport.Write(program, pattern, bends, settings);
            output.Summary = part.Surfaces.Count + " pinda, " + part.Lines.Count + " painet";
        }
        output.Files.Add((Path.GetFileName(dxf), File.ReadAllBytes(dxf)));
        output.Files.Add((Path.GetFileName(program), File.ReadAllBytes(program)));
        output.Summary = machine + ": " + settings.Material + ", " + settings.UpperTool.Trim() + " / " + settings.LowerTool.Trim() + " · " + output.Summary +
            (own == null ? "" : " · sinu painete järjekord");
        return output;
    }
}
