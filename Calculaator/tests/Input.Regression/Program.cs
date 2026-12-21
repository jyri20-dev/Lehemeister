using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

// Input safety: locale-independent number parsing (GAP-7) and the parts grid +/- shortcut (UX-1).
// WPF controls need an STA thread; nothing is shown on screen.
// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

Exception? failure = null;
var sta = new Thread(() => { try { Run(); } catch (Exception ex) { failure = ex; } });
sta.SetApartmentState(ApartmentState.STA);
sta.Start();
sta.Join();
if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
Console.WriteLine($"Input safety: {passed} checks passed.");

void Run()
{
    // ── NumberInput: the same answer on every Windows locale ─────────────────
    var etDot = (CultureInfo)CultureInfo.GetCultureInfo("et-EE").Clone();
    etDot.NumberFormat.NumberDecimalSeparator = ".";          // this PC: et-EE with '.' as decimal point
    etDot.NumberFormat.NumberGroupSeparator = "\u00A0";
    var cultures = new[] { CultureInfo.GetCultureInfo("et-EE"), etDot, CultureInfo.GetCultureInfo("en-US"),
        CultureInfo.GetCultureInfo("de-DE"), CultureInfo.GetCultureInfo("fr-FR"), CultureInfo.InvariantCulture };

    var accepted = new (string Text, string[] Units, double Expected)[]
    {
        ("1,5", [], 1.5), ("1.5", [], 1.5), ("0,180", [], 0.18), ("0.180", [], 0.18), ("0,12", [], 0.12),
        ("2,5", [], 2.5), ("3,01", [], 3.01), ("1,500", [], 1.5), ("1.500", [], 1.5),
        ("1 500", [], 1500), ("1\u00A0500", [], 1500), ("1\u202F500", [], 1500), ("10 000 000", [], 10_000_000),
        ("1 500,5", [], 1500.5), ("1 500.5", [], 1500.5),
        ("-25", [], -25), ("+5", [], 5), ("\u221225", [], -25), ("-2,5", [], -2.5),
        (".5", [], 0.5), (",5", [], 0.5), ("5,", [], 5), ("  2,5  ", [], 2.5), ("007", [], 7),
        ("12mm", ["mm"], 12), ("12 mm", ["mm"], 12), ("12MM", ["mm"], 12), ("12,5 mm", ["mm"], 12.5),
        ("45°", ["°"], 45), ("0,5 s", ["s"], 0.5), ("12000 mm/min", ["mm/min", "mm"], 12000), ("3000", ["mm"], 3000),
    };
    var refused = new (string? Text, string[] Units)[]
    {
        ("", []), ("   ", []), (null, []), ("abc", []), ("1.500,5", []), ("1,500.5", []), ("1.000.000", []), ("1,000,000", []),
        ("12mm", []), ("12cm", ["mm"]), ("mm", ["mm"]), ("12 mm mm", ["mm"]), ("1e3", []), ("1E-3", []), ("NaN", []), ("Infinity", []),
        ("\u221E", []), ("0x10", []), ("$5", []), ("5€", []), ("1 5", []), ("1500 000", []), ("1  500", []), ("1 500 00", []),
        ("1,5 0", []), ("- 5", []), ("5-", []), ("+-5", []), ("--5", []), ("-", []), (",", []), (".", []),
        ("1'500", []), ("1_500", []), ("\u0661\u0662", []), ("12,5,", []), ("2..5", []),
    };

    foreach (var culture in cultures)
    {
        CultureInfo.CurrentCulture = culture;
        string name = culture.Name.Length == 0 ? "invariant" : culture == etDot ? "et-EE ('.' decimal)" : culture.Name;
        Check(accepted.All(a => NumberInput.TryParse(a.Text, out var v, a.Units) && Math.Abs(v - a.Expected) < 1e-12),
            $"{name}: {accepted.Length} typed numbers read as expected");
        Check(refused.All(r => !NumberInput.TryParse(r.Text, out var v, r.Units) && v == 0),
            $"{name}: {refused.Length} ambiguous or malformed texts refused");
    }
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");

    foreach (var (text, units, expected) in accepted)
        Check(NumberInput.TryParse(text, out var v, units) && Math.Abs(v - expected) < 1e-12, $"'{text}' -> {expected.ToString(CultureInfo.InvariantCulture)}");
    foreach (var (text, units) in refused)
        Check(!NumberInput.TryParse(text, out _, units), $"'{text ?? "null"}' refused");
    Check(NumberInput.TryParse("-0", out var negativeZero) && negativeZero == 0 && !double.IsNegative(negativeZero), "'-0' is plain 0");
    Check(NumberInput.TryParse("1 234 567,891", out var big) && big == 1234567.891, "grouped number with decimals");

    // The old code (double.TryParse with the current culture) against the shared parser.
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    Check(double.TryParse("0,12", out var oldEn) && oldEn == 12 && NumberInput.TryParse("0,12", out var newEn) && newEn == 0.12,
        "en-US: '0,12' was 12, now 0.12");
    Check(double.TryParse("3,01", out var oldThk) && oldThk == 301 && NumberInput.TryParse("3,01", out var newThk) && newThk == 3.01,
        "en-US: '3,01' was 301, now 3.01");
    CultureInfo.CurrentCulture = etDot;
    Check(!double.TryParse("2,5", out _) && NumberInput.TryParse("2,5", out var newDot) && newDot == 2.5,
        "et-EE with '.': '2,5' was refused (override cleared), now 2.5");
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");
    Check(!double.TryParse("0.12", out _) && NumberInput.TryParse("0.12", out var newEt) && newEt == 0.12,
        "et-EE: '0.12' was refused, now 0.12");

    // Whole numbers: a '.' or ',' in a count is refused, "1.000" could be 1 or 1000.
    var ints = new (string Text, int Expected)[] { ("7", 7), ("1 000", 1000), ("1\u00A0000", 1000), ("-3", -3), ("+4", 4), ("2147483647", int.MaxValue), (" 12 ", 12) };
    foreach (var (text, expected) in ints)
        Check(NumberInput.TryParseInt(text, out var n) && n == expected, $"int '{text}' -> {expected}");
    foreach (var text in new[] { "1,5", "1.000", "10.0", "1,000", "2147483648", "", "abc", "1e3", "5 tk" })
        Check(!NumberInput.TryParseInt(text, out var n) && n == 0, $"int '{text}' refused");
    Check(NumberInput.TryParseInt("5 tk", out var pieces, "tk") && pieces == 5, "int unit 'tk' when named");

    // ── UX-1: the +/- quantity shortcut never takes typed characters ─────────
    Check(InputKeys.QuantityDelta(Key.OemPlus, ModifierKeys.None, false, true) == 1, "'+' on quantity cell: +1");
    Check(InputKeys.QuantityDelta(Key.Add, ModifierKeys.None, false, true) == 1, "numpad '+' on quantity cell: +1");
    Check(InputKeys.QuantityDelta(Key.OemMinus, ModifierKeys.None, false, true) == -1, "'-' on quantity cell: -1");
    Check(InputKeys.QuantityDelta(Key.Subtract, ModifierKeys.None, false, true) == -1, "numpad '-' on quantity cell: -1");
    Check(InputKeys.QuantityDelta(Key.OemPlus, ModifierKeys.Shift, false, true) == 10, "Shift+'+' ('?'): +10");
    Check(InputKeys.QuantityDelta(Key.OemMinus, ModifierKeys.Shift, false, true) == -10, "Shift+'-' ('_'): -10");
    Check(InputKeys.QuantityDelta(Key.OemPlus, ModifierKeys.Control, false, true) == 100, "Ctrl+'+': +100");
    Check(InputKeys.QuantityDelta(Key.Subtract, ModifierKeys.Control | ModifierKeys.Shift, false, true) == -1000, "Ctrl+Shift+'-': -1000");
    Check(InputKeys.QuantityDelta(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Alt, false, true) == 0, "AltGr+'+' ('\\') is not a shortcut");
    Check(InputKeys.QuantityDelta(Key.A, ModifierKeys.None, false, true) == 0, "other keys are not shortcuts");
    foreach (var key in new[] { Key.OemPlus, Key.Add, Key.OemMinus, Key.Subtract })
        foreach (var mods in new[] { ModifierKeys.None, ModifierKeys.Shift, ModifierKeys.Control })
        {
            Check(InputKeys.QuantityDelta(key, mods, typingText: true, onQuantityColumn: true) == 0, $"{key}+{mods} while editing a cell: typed, not a shortcut");
            Check(InputKeys.QuantityDelta(key, mods, typingText: false, onQuantityColumn: false) == 0, $"{key}+{mods} on another column (type-to-edit '-25..25'): not a shortcut");
        }

    Check(InputKeys.IsTypingText(new TextBox()), "text box takes typed text");
    Check(InputKeys.IsTypingText(new PasswordBox()), "password box takes typed text");
    Check(!InputKeys.IsTypingText(new Button()) && !InputKeys.IsTypingText(new DataGrid()) && !InputKeys.IsTypingText(null),
        "button, grid and nothing do not");
    var host = new StackPanel(); var inner = new TextBlock(); var nameBox = new TextBox();
    host.Children.Add(inner); host.Children.Add(nameBox);
    Check(InputKeys.IsTypingText(nameBox) && !InputKeys.IsTypingText(inner) && !InputKeys.IsTypingText(host), "only the text box in a panel");
    var notEditing = new DataGridCell { Content = new TextBlock() };
    Check(!InputKeys.IsTypingText(notEditing) && !InputKeys.IsTypingText(notEditing.Content), "grid cell not in edit mode: shortcuts allowed");

    // ── Visible feedback on a rejected field ──────────────────────────────────
    var box = new TextBox { Text = "abc", ToolTip = "Vahe mm" };
    Check(!InputFeedback.Number(box, out var gap, "Vahe peab olema arv", v => v >= 0, "mm") && gap == 0 && InputFeedback.IsMarked(box),
        "invalid field is marked");
    Check(Equals(box.ToolTip, "Vahe peab olema arv") && box.BorderBrush is SolidColorBrush { Color: var red } && red == Color.FromRgb(0xDC, 0x26, 0x26),
        "marked field: red border and the reason as tooltip");
    box.Text = "2,5 mm";
    Check(InputFeedback.Number(box, out gap, "Vahe peab olema arv", v => v >= 0, "mm") && gap == 2.5 && !InputFeedback.IsMarked(box),
        "corrected field is accepted");
    Check(Equals(box.ToolTip, "Vahe mm") && box.ReadLocalValue(Control.BorderBrushProperty) == DependencyProperty.UnsetValue
          && box.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue, "original tooltip and style colours come back");
    box.Text = "-1";
    Check(!InputFeedback.Number(box, out _, "Vahe peab olema arv", v => v >= 0, "mm") && InputFeedback.IsMarked(box), "out-of-range value is marked");
    var qty = new TextBox { Text = "1,5" };
    Check(!InputFeedback.Integer(qty, out _, "Kogus", n => n >= 1) && InputFeedback.IsMarked(qty), "fractional count is marked");
    qty.Text = "12";
    Check(InputFeedback.Integer(qty, out var q, "Kogus", n => n >= 1) && q == 12 && !InputFeedback.IsMarked(qty), "whole count accepted");

    // ── Grid cells: two-way binding through NumberInputConverter ──────────────
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    var row = new CellRow { Thickness = 3, Quantity = 4 };
    (TextBox Cell, BindingExpression Expression) Bind(string path, string rule)
    {
        var cell = new TextBox();
        var binding = new Binding(path) { Source = row, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit,
            Converter = new NumberInputConverter(), ConverterParameter = rule, StringFormat = "{0:F1}" };
        return (cell, (BindingExpression)BindingOperations.SetBinding(cell, TextBox.TextProperty, binding));
    }
    var (thicknessCell, thicknessBinding) = Bind(nameof(CellRow.Thickness), "positive");
    Check(thicknessCell.Text == "3.0", "cell shows the value with the column format");
    void TypeInto(TextBox cell, BindingExpression expression, string text) { cell.Text = text; expression.UpdateSource(); }
    TypeInto(thicknessCell, thicknessBinding, "2,5");
    Check(row.Thickness == 2.5 && !Validation.GetHasError(thicknessCell), "cell '2,5' writes 2.5 (a plain binding makes it 25, see below)");
    TypeInto(thicknessCell, thicknessBinding, "1,25 mm");
    Check(row.Thickness == 1.25 && !Validation.GetHasError(thicknessCell), "cell '1,25 mm' writes 1.25");
    TypeInto(thicknessCell, thicknessBinding, "abc");
    Check(row.Thickness == 1.25 && Validation.GetHasError(thicknessCell), "cell 'abc': value kept, cell shows an error");
    TypeInto(thicknessCell, thicknessBinding, "0");
    Check(row.Thickness == 1.25 && Validation.GetHasError(thicknessCell), "cell '0' for a positive value: kept, error");
    TypeInto(thicknessCell, thicknessBinding, "1.500,5");
    Check(row.Thickness == 1.25 && Validation.GetHasError(thicknessCell), "cell '1.500,5': kept, error");
    var (qtyCell, qtyBinding) = Bind(nameof(CellRow.Quantity), "positive");
    TypeInto(qtyCell, qtyBinding, "-3");
    Check(row.Quantity == 4 && Validation.GetHasError(qtyCell), "quantity cell '-3' (now typeable): kept, error");
    TypeInto(qtyCell, qtyBinding, "1,5");
    Check(row.Quantity == 4 && Validation.GetHasError(qtyCell), "quantity cell '1,5': kept, error");
    TypeInto(qtyCell, qtyBinding, "1 000");
    Check(row.Quantity == 1000 && !Validation.GetHasError(qtyCell), "quantity cell '1 000' writes 1000");
    var (perimeterCell, perimeterBinding) = Bind(nameof(CellRow.Perimeter), "nonnegative");
    TypeInto(perimeterCell, perimeterBinding, "0");
    Check(row.Perimeter == 0 && !Validation.GetHasError(perimeterCell), "non-negative cell accepts 0");

    var (kerfCell, kerfBinding) = Bind(nameof(CellRow.Kerf), "nonnegative");
    TypeInto(kerfCell, kerfBinding, "0,18");
    Check(row.Kerf == 0.18 && !Validation.GetHasError(kerfCell), "nullable cell '0,18' writes 0.18");
    TypeInto(kerfCell, kerfBinding, "");
    Check(row.Kerf == null && !Validation.GetHasError(kerfCell), "nullable cell left empty writes null (machine default)");
    TypeInto(kerfCell, kerfBinding, "abc");
    Check(row.Kerf == null && Validation.GetHasError(kerfCell), "nullable cell 'abc': kept, error");

    // The bug the converter removes: without it WPF converts grid cells with its own en-US culture
    // (independent of Windows) and "2,5" silently becomes 25, with no error shown.
    var plainCell = new TextBox();
    var plain = (BindingExpression)BindingOperations.SetBinding(plainCell, TextBox.TextProperty,
        new Binding(nameof(CellRow.Thickness)) { Source = row, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit });
    TypeInto(plainCell, plain, "2,5");
    Check(row.Thickness == 25 && !Validation.GetHasError(plainCell), "plain grid binding turns '2,5' into 25 silently (reason for the converter)");

    // ── The changed pages: XAML loads (nothing is shown) and typed numbers reach the model correctly ──
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");   // the worst case for the old code
    var app = new App();
    app.InitializeComponent();                                           // application styles the pages use (no stand-ins)
    int NumberColumns(object? grid) => (grid as DataGrid)?.Columns.OfType<DataGridTextColumn>()
        .Count(c => (c.Binding as Binding)?.Converter is NumberInputConverter) ?? -1;
    T Field<T>(FrameworkElement page, string name) where T : class => (T)page.FindName(name);
    object? Call(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

    var calc = new CalcPage(null!);
    Check(NumberColumns(calc.FindName("PartsGrid")) == 6, "calculation page loads; its 6 typed number columns use NumberInput");
    var tech = new TechnologyEditorPage();
    Check(NumberColumns(tech.FindName("TechGrid")) == 7, "technology page loads; its 7 number columns use NumberInput");
    // 2.7.3 (Jüri): lisatöö koguse lahter eemaldati dialoogist; alles on ainult „Tk hind €” veerg
    Check(NumberColumns(new OperationsDialog("Detail", new List<PartOperation>()).FindName("OpsGrid")) == 1, "operations dialog loads; its 1 number column (unit price) uses NumberInput");
    // Vana projekti lisatöö kogus (≠ 1) korrutab hinda ja aega: ainult-loetav veerg „Kogus” on nähtav ainult siis, kui seda on.
    DataGridColumn QuantityColumn(object? grid) => ((DataGrid)grid!).Columns.First(c => c.Header as string == "Kogus");
    var newOpsGrid = new OperationsDialog("Detail", new List<PartOperation>()).FindName("OpsGrid");
    Check(QuantityColumn(newOpsGrid).IsReadOnly && QuantityColumn(newOpsGrid).Visibility == Visibility.Collapsed,
        "operations dialog: the read-only 'Kogus' column is hidden while every operation has quantity 1");
    var oldOps = new List<PartOperation> { new() { Code = "KEERE", Name = "Keermestamine", Quantity = 3, UnitPrice = 2 }, new() { Code = "LIHV", Name = "Lihvimine" } };
    var oldDialog = new OperationsDialog("Detail", oldOps);
    var oldOpsGrid = oldDialog.FindName("OpsGrid");
    Check(QuantityColumn(oldOpsGrid).Visibility == Visibility.Visible && NumberColumns(oldOpsGrid) == 1 && ((TextBlock)oldDialog.FindName("TxtOpsTotal")).Text == "6.00 EUR",
        "operations dialog: an old project's quantity 3 shows the 'Kogus' column (still 1 NumberInput column) and the total it multiplies");
    Check(NumberColumns(new TubeCalculatorPage().FindName("CutGrid")) == 3, "tube page loads; 3 number columns use NumberInput");
    Check(new MachinesPage(null!) != null && new SettingsPage(null!) != null && new AddManualPartDialog() != null
          && new DrawingPreparationWindow() != null, "machines, settings, manual part and drawing windows load");

    // Technology rule editor (GAP-7 site): "0,5" s was 5 s on en-US, a typo cleared the override.
    var rule = new TechnologyRule { Id = "t", PierceTimeSec = 0.3, KerfMm = 0.12, ThicknessMinMm = 1, ThicknessMaxMm = 3 };
    var techGrid = Field<DataGrid>(tech, "TechGrid");
    techGrid.ItemsSource = new List<TechnologyRule> { rule };
    techGrid.SelectedItem = rule;
    var pierceBox = Field<TextBox>(tech, "TxtPierceTime");
    Check(pierceBox.Text == 0.3.ToString("0.######"), "rule fields filled without rounding");
    pierceBox.Text = "0,5";
    Check(rule.PierceTimeSec == 0.5 && !InputFeedback.IsMarked(pierceBox), "pierce time '0,5' -> 0.5 s on en-US Windows");
    pierceBox.Text = "0,5x";
    Check(rule.PierceTimeSec == 0.5 && InputFeedback.IsMarked(pierceBox), "typo keeps 0.5 s and marks the field (was: override cleared)");
    pierceBox.Text = "";
    Check(rule.PierceTimeSec == null && !InputFeedback.IsMarked(pierceBox), "empty pierce time = machine default");
    Field<TextBox>(tech, "TxtThkMax").Text = "3,01";
    Check(rule.ThicknessMaxMm == 3.01, "max thickness '3,01' -> 3.01 (was 301 on en-US)");
    Field<TextBox>(tech, "TxtKerf").Text = "0,180";
    Check(rule.KerfMm == 0.18, "kerf '0,180' -> 0.18");

    // Machine editor: an unreadable value blocks the save instead of being skipped under "Salvestatud".
    var machinesPage = new MachinesPage(null!);
    var machine = new MachineConfig { Id = "m", Name = "M", PierceTimeSec = 0.4 };
    var machinesGrid = Field<DataGrid>(machinesPage, "MachinesGrid");
    machinesGrid.ItemsSource = new List<MachineConfig> { machine };
    machinesGrid.SelectedItem = machine;
    var machinePierce = Field<TextBox>(machinesPage, "EditPierce");
    machinePierce.Text = "0,5 sek";
    Call(machinesPage, "BtnSaveMachine_Click", null, null);
    Check(machine.PierceTimeSec == 0.4 && InputFeedback.IsMarked(machinePierce)
          && Field<TextBlock>(machinesPage, "TxtSaveStatus").Text.StartsWith("Paranda"), "machine: invalid pierce time is marked and nothing is saved");

    // Nesting page: gap with a comma, invalid sheet 2 stops the run (was: silently left out).
    var nest = new NestPage(null!);
    var gapBox = Field<TextBox>(nest, "TxtGap");
    gapBox.Text = "abc";
    Check(InputFeedback.IsMarked(gapBox), "nesting gap 'abc' is marked while typing");
    // 24.09 (Jüri): PartSpacingPolicy refuses a positive gap below the thickness minimum (5 mm up to 5 mm thick)
    gapBox.Text = "2,5";
    Check(InputFeedback.IsMarked(gapBox), "nesting gap '2,5' is marked: below the 5 mm minimum");
    gapBox.Text = "7,5";
    Check(!InputFeedback.IsMarked(gapBox), "nesting gap '7,5' accepted (comma decimal)");
    Field<CheckBox>(nest, "ChkUseSecondSheet").IsChecked = true;
    var sheet2 = Field<TextBox>(nest, "TxtSheetW2");
    sheet2.Text = "4000x";
    var args = new object?[] { null, null, null };
    Check(Call(nest, "TryParseParams", args) is false && InputFeedback.IsMarked(sheet2), "used sheet 2 with an unreadable size stops nesting");
    sheet2.Text = "4 000";
    Check(Call(nest, "TryParseParams", args) is true && (double)args[0]! == 7.5 && (double)args[1]! == 10
          && ((List<(double Width, double Height, string Name)>)args[2]!).Count == 2, "gap 7.5, margin 10 and both sheets read");
    Field<CheckBox>(nest, "ChkUseSecondSheet").IsChecked = false;
    sheet2.Text = "abc";
    Check(Call(nest, "TryParseParams", args) is true && !InputFeedback.IsMarked(sheet2), "unused sheet 2 is not checked");

    // 2.7.17 (U3): impordi duplikaadiotsing – sama tulemus mis 2.7.16, ajapiir, UI-lõim ei külmu (ImportDuplicates.cs).
    ImportDuplicates.Run(Check, calc);
}

sealed class CellRow
{
    public double Thickness { get; set; }
    public int Quantity { get; set; }
    public double Perimeter { get; set; } = 5;
    public double? Kerf { get; set; } = 0.1;
}
