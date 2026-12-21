using System.ComponentModel;
using System.Globalization;
using System.IO;
using FinestSteelCalculator.Core.Common;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Sorteerija S1: üks detail dialoogis „Joonise detailid” (üks Core'i <see cref="SorterPartInfo"/>). Nimi, kogus ja paksus on
/// muudetavad; märkida saab valmis detaile ja neid, mille ainus viga on nimi (operaator parandab nime). Muud Core'i olekud (toetamata
/// kontuur, silt ilma kontuurita, kattuvad detailid jne) on punased ja jäävad märkimata koos Core'i põhjusega (Jüri vastus 8).</summary>
public sealed class SorterPartRow : INotifyPropertyChanged
{
    private bool _selected;
    private string _name = "";
    private string _quantityText = "";
    private bool _quantityEdited;
    private string _thicknessText = "";
    private string? _nameError;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string SourceFile { get; init; } = "";
    public string FileName => Path.GetFileName(SourceFile);
    public int Index { get; init; }
    /// <summary>Nimi sildilt (Core'i nimi pärast tema enda puhastust).</summary>
    public string LabelName { get; init; } = "";
    public int LabelQuantity { get; init; }
    /// <summary>Korrastaja tuvastatud materjalikaust (Roostevaba, Corten, Must S355 …); tühi = materjal teadmata.</summary>
    public string Material { get; init; } = "";
    /// <summary>Täpsem mark, kui tekstist selgus (1.4301, S355J2); tühi = pole.</summary>
    public string MaterialGrade { get; init; } = "";
    /// <summary>„label” (detaili enda tekst) või „drawing” (muu joonise tekst); tühi = materjal teadmata.</summary>
    public string MaterialOrigin { get; init; } = "";
    public string MaterialText => Material.Length == 0 ? "" : Material + (MaterialGrade.Length > 0 ? " " + MaterialGrade : "");
    /// <summary>Paksus sildilt (mm); null = sildil paksust pole.</summary>
    public double? LabelThicknessMm { get; init; }
    public string CoreStatus { get; private set; } = "";
    public string? Note { get; private set; }
    public bool Ready { get; private set; }
    public bool NameProblemOnly { get; private set; }
    public string SizeText { get; private set; } = "";
    public int Entities { get; private set; }
    public double Width { get; private set; }
    public double Height { get; private set; }
    /// <summary>S2: Core ei saanud detaili ise eraldada (segane); kontuuri saab valida klõpsuga (<c>ContourPickWindow</c>).</summary>
    public bool NeedsChoice { get; private set; }
    /// <summary>S2: kontuur on valitud klõpsuga (Core'i olek „Valmis (käsitsi valitud)”).</summary>
    public bool ChosenManually { get; private set; }
    /// <summary>Sildi punkt joonise koordinaatides (eelvaate punane punkt); null = Core ei andnud.</summary>
    public System.Windows.Point? LabelPoint { get; private set; }

    /// <summary>Lisada saab valmis detaili ja detaili, mille ainus probleem on nimi.</summary>
    public bool CanSelect => Ready || NameProblemOnly;

    /// <summary>Kontuuri saab valida (või uuesti valida) klõpsuga.</summary>
    public bool CanPick => NeedsChoice || ChosenManually;

    /// <summary>Nime saab muuta: lisatav rida või segane rida enne kontuuri valikut (Core kontrollib nime valikul).</summary>
    public bool CanEdit => CanSelect || NeedsChoice;

    /// <summary>S2: Core'i vastus pärast õnnestunud kontuuri valikut; rida muutub valmis ja märgituks. Nimi, kogus ja paksus jäävad dialoogi omad.</summary>
    public void ApplyChoice(SorterPartInfo part)
    {
        Fill(part);
        foreach (var name in new[] { nameof(CoreStatus), nameof(Note), nameof(Ready), nameof(NameProblemOnly), nameof(SizeText), nameof(Entities), nameof(NeedsChoice),
                     nameof(ChosenManually), nameof(CanSelect), nameof(CanPick), nameof(CanEdit), nameof(StatusText), nameof(Kind) })
            Changed(name);
        IsSelected = CanSelect;
    }

    private void Fill(SorterPartInfo part)
    {
        CoreStatus = part.Status;
        Note = part.Note;
        Ready = part.Ready;
        NameProblemOnly = part.NameProblemOnly;
        Entities = part.Entities;
        Width = part.Width;
        Height = part.Height;
        SizeText = part.Width > 0 && part.Height > 0 ? $"{Fmt(part.Width)} × {Fmt(part.Height)}" : "";
        NeedsChoice = part.NeedsChoice;
        ChosenManually = part.ChosenManually;
        LabelPoint = part.LabelX is double x && part.LabelY is double y ? new System.Windows.Point(x, y) : null;
    }

    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (!CanSelect && value) return;
            if (_selected == value) return;
            _selected = value;
            Changed(nameof(IsSelected));
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            _name = value ?? "";
            Changed(nameof(Name));
        }
    }

    /// <summary>Kogus lahtris. Operaatori sisestus jääb alles ka komplektide arvu muutmisel (<see cref="ApplyMultiplier"/>); tühjaks tehtud lahter
    /// täitub jälle sildi järgi.</summary>
    public string QuantityText
    {
        get => _quantityText;
        set
        {
            _quantityText = value ?? "";
            _quantityEdited = !string.IsNullOrWhiteSpace(_quantityText);
            Changed(nameof(QuantityText));
            Changed(nameof(QuantityMissing));
        }
    }

    /// <summary>Kogus on operaatori sisestatud (mitte sildi kogus × komplektide arv).</summary>
    public bool QuantityEdited => _quantityEdited;

    /// <summary>Sildi kogus × komplektide arv, kui operaator pole kogust ise sisestanud. Sildil kogust pole (0) → lahter jääb tühjaks: kogust ei
    /// eeldata 1-ks, operaator sisestab selle (Jüri vastus 12).</summary>
    public void ApplyMultiplier(int multiplier)
    {
        if (_quantityEdited) return;
        _quantityText = LabelQuantity > 0 ? (LabelQuantity * (long)Math.Max(multiplier, 1)).ToString(CultureInfo.InvariantCulture) : "";
        Changed(nameof(QuantityText));
        Changed(nameof(QuantityMissing));
    }

    /// <summary>Kogus puudub või ei ole täisarv ≥ 1 (punane lahter; märgitud real blokeerib lisamise).</summary>
    public bool QuantityMissing => !TryQuantity(out _);

    public string ThicknessText
    {
        get => _thicknessText;
        set { _thicknessText = value ?? ""; Changed(nameof(ThicknessText)); Changed(nameof(ThicknessMissing)); }
    }

    /// <summary>Nime viga (Calculaatori dialoogi kontroll: Core'i nimereegel ja kordumatus); null = sobib.</summary>
    public string? NameError
    {
        get => _nameError;
        set { _nameError = value; Changed(nameof(NameError)); Changed(nameof(StatusText)); Changed(nameof(Kind)); }
    }

    public bool TryQuantity(out int quantity) => NumberInput.TryParseInt(_quantityText, out quantity) && quantity >= 1;

    /// <summary>Paksus mm; tühi lahter = paksuseta (true, null). False = lahtris on midagi, mis ei ole positiivne arv.</summary>
    public bool TryThickness(out double? thicknessMm)
    {
        thicknessMm = null;
        if (string.IsNullOrWhiteSpace(_thicknessText)) return true;
        if (!NumberInput.TryParse(_thicknessText, out double value, "mm") || !(value > 0) || !double.IsFinite(value)) return false;
        thicknessMm = value;
        return true;
    }

    public bool ThicknessMissing => !TryThickness(out var t) || t == null;

    /// <summary>Paksus muudeti dialoogis (paksuse päritolu „manual”, mitte „label”).</summary>
    public bool ThicknessEdited => TryThickness(out var t) && t != null && (LabelThicknessMm is not double label || Math.Abs(label - t.Value) > 1e-9);

    public string StatusText => _nameError != null ? SorterTexts.T("Nimi ei sobi") + ": " + _nameError
        : string.IsNullOrWhiteSpace(Note) ? CoreStatus : CoreStatus + " – " + Note;

    /// <summary>„ok”, „error” (vigane või nimi ei sobi) – oleku värv.</summary>
    public string Kind => _nameError != null || !Ready ? "error" : "ok";

    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    public static SorterPartRow From(string sourceFile, SorterPartInfo part, int multiplier)
    {
        double? thickness = part.Thickness != null && double.TryParse(part.Thickness, NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && t > 0 ? t : null;
        var row = new SorterPartRow
        {
            SourceFile = sourceFile, Index = part.Index, LabelName = part.Name, LabelQuantity = part.Quantity, LabelThicknessMm = thickness,
            Name = part.Name,
            Material = part.Material ?? "", MaterialGrade = part.MaterialGrade ?? "", MaterialOrigin = part.MaterialOrigin ?? "",
            ThicknessText = thickness is double v ? Fmt(v) : "",
        };
        row.Fill(part);
        row.ApplyMultiplier(multiplier);
        return row;
    }

    private static string Fmt(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>Sorteerija nimereeglid Calculaatori poolel. Nime enda reegel (12 märki, Windowsi keelatud ja reserveeritud nimed) on Jüri Core'i
/// <c>Drawing.NameProblem</c> / <c>CleanName</c> (<see cref="SorterHostChild.NameProblem"/>); siin on ainult see, mida korrastajas pole:
/// sama nimega detailide nummerdus POS1, POS2 … (Jüri vastus 6, arv piiramata) ja kordumatus ühe joonise märgitud detailide vahel
/// (iga detail on eraldi kalkulatsiooni rida ja eraldi fail).</summary>
public static class SorterNaming
{
    public const string AutoPrefix = "POS";

    /// <summary>Ühe joonise piires: kui mitu detaili kannab sama nime (tõstutundetult), saavad need järjest nimed POS1, POS2 … ;
    /// number, mis on joonisel juba mõne teise detaili nimi, jäetakse vahele. Teised nimed ei muutu.</summary>
    public static void AssignAutomaticNames(IEnumerable<SorterPartRow> rows)
    {
        foreach (var file in rows.GroupBy(r => r.SourceFile, StringComparer.OrdinalIgnoreCase))
        {
            var list = file.OrderBy(r => r.Index).ToList();
            var duplicateNames = list.GroupBy(r => r.LabelName.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (duplicateNames.Count == 0) continue;
            var taken = list.Where(r => !duplicateNames.Contains(r.LabelName.Trim())).Select(r => r.LabelName.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int next = 1;
            foreach (var row in list.Where(r => duplicateNames.Contains(r.LabelName.Trim())))
            {
                string name;
                do name = AutoPrefix + (next++).ToString(CultureInfo.InvariantCulture); while (taken.Contains(name));
                taken.Add(name);
                row.Name = name;
            }
        }
    }

    /// <summary>Kontrollib märgitud ridade nimed (<see cref="SorterPartRow.NameError"/>); märkimata ridadel jääb ainult Core'i olek, v.a segane rida
    /// (S2), mille nimi peab sobima enne kontuuri valikut (Core keeldub muidu). Tagastab vigaste märgitud ridade arvu.</summary>
    public static int Validate(IEnumerable<SorterPartRow> rows)
    {
        int errors = 0;
        foreach (var file in rows.GroupBy(r => r.SourceFile, StringComparer.OrdinalIgnoreCase))
        {
            var selected = file.Where(r => r.IsSelected).ToList();
            var counts = selected.GroupBy(r => SorterHostChild.CleanName(r.Name.Trim()), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            foreach (var row in file)
            {
                if (!row.IsSelected)
                {
                    row.NameError = row.NeedsChoice ? Localize(SorterHostChild.NameProblem(SorterHostChild.CleanName(row.Name.Trim()))) : null;
                    continue;
                }
                string clean = SorterHostChild.CleanName(row.Name.Trim());
                string? problem = Localize(SorterHostChild.NameProblem(clean));
                if (problem == null && counts.TryGetValue(clean, out int n) && n > 1) problem = SorterTexts.T(SorterTexts.NameDuplicate);
                row.NameError = problem;
                if (problem != null) errors++;
            }
        }
        return errors;
    }

    private static readonly System.Text.RegularExpressions.Regex TooLong = new(@"^nimi on (\d+) märki, lubatud (\d+)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Core'i nimereegli põhjused (eesti keeles, „; ” vahel) dialoogi keelde; tundmatu põhjus jääb nagu on.</summary>
    public static string? Localize(string? problem)
    {
        if (problem == null) return null;
        return string.Join("; ", problem.Split("; ").Select(reason =>
        {
            var m = TooLong.Match(reason);
            if (m.Success) return SorterTexts.Fmt(SorterTexts.NameTooLong, m.Groups[1].Value, m.Groups[2].Value);
            return reason is SorterTexts.NameMissing or SorterTexts.NameReserved or SorterTexts.NameEndsWithDot ? SorterTexts.T(reason) : reason;
        }));
    }
}
