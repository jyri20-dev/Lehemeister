using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// Sorteerija S2: eelvaade dialoogis „Joonise detailid” (kogu joonis hall, valitud detail esile, sildi punkt), segase detaili kontuuri valik klõpsuga
/// (<see cref="ContourPickWindow"/>: hõljutus = Core'i contour-at, klõps = choose, Esc katkestab), valiku kordamine ekspordis (stateless lapsprotsess)
/// ja nime kontroll reaalajas ka valikut ootaval real. Ainult jooksu ajal loodud sünteetilised joonised. Ekraanipildid (ET/EN, 1366 px) ainult
/// keskkonnamuutujaga CALCULAATOR_SORTER_SCREENSHOTS.
/// </summary>
sealed class SorterS2Smoke : ISmokeSection
{
    public string Title => "sorter S2: preview and contour choice by click (DxfSorter.Core session)";

    // Click points (drawing coordinates) of the synthetic drawing.
    static readonly Point PickInside = new(110, 5), LongInside = new(220, 25), B2Inside = new(310, 5), Nowhere = new(1000, 1000);

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), "s2-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string drawing = Path.Combine(dir, "valik.dxf");
        WriteChoiceDrawing(drawing);
        // As in the app: awaits in the dialog come back to the UI thread.
        var savedContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try
        {
            Geometry(check);
            Host(check, dir, drawing);
            Session(check, dir, drawing);
            Child(check, dir, drawing);
            Dialog(check, dir, drawing);
            Page(ctx, dir, drawing);
            Naming(check);
            Screenshots(check, dir, drawing);
        }
        finally
        {
            StepImportHooks.Reset();
            SynchronizationContext.SetSynchronizationContext(savedContext);
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── 1. Drawing of Core shapes: arcs counter-clockwise, bulge direction ──────────────────────────────────────────
    static void Geometry(Action<bool, string> check)
    {
        var arc = ShapeCanvas.Build(new[] { new SorterShape { Kind = 1, CenterX = 0, CenterY = 0, Radius = 10, StartAngle = 0, EndAngle = 90 } }).Bounds;
        check(Math.Abs(arc.Left) < 0.01 && Math.Abs(arc.Right - 10) < 0.01 && Math.Abs(arc.Top) < 0.01 && Math.Abs(arc.Bottom - 10) < 0.01,
            $"an ARC 0→90° is the counter-clockwise quarter in the first quadrant ({arc})");
        var bulge = ShapeCanvas.Build(new[] { new SorterShape { Kind = 3, Vertices = new double[] { 0, 0, 1, 10, 0, 0 } } }).Bounds;
        check(Math.Abs(bulge.Top + 5) < 0.01 && Math.Abs(bulge.Bottom) < 0.01, $"bulge +1 from (0;0) to (10;0) is the half circle below (counter-clockwise) ({bulge})");
        var circle = ShapeCanvas.Build(new[] { new SorterShape { Kind = 2, CenterX = 5, CenterY = 5, Radius = 5 } }).Bounds;
        check(Math.Abs(circle.Width - 10) < 0.01 && Math.Abs(circle.Height - 10) < 0.01, $"a CIRCLE is drawn whole ({circle})");
    }

    // ── 2. The stateless host replays choices (analyze and export read the drawing again) ───────────────────────────
    static void Host(Action<bool, string> check, string dir, string drawing)
    {
        var plain = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = drawing, Workspace = Path.Combine(dir, "ws") });
        var pick = plain.Parts.FirstOrDefault(p => p.Name == "PICK");
        var longName = plain.Parts.FirstOrDefault(p => p.Name == "ABCDEFGHIJKLM");
        check(plain.Status == SorterFileStatus.Labelled && plain.Parts.Count == 4 && pick is { Ready: false, NeedsChoice: true } && longName is { NeedsChoice: true }
              && plain.Parts.Count(p => p.Ready) == 2 && pick.LabelX is double && pick.LabelY is double,
            $"the synthetic drawing: A1 and B2 ready, PICK and the 13-character name need a contour choice, label points known: {string.Join(", ", plain.Parts.Select(p => $"{p.Name}:{p.Status}"))}");
        if (pick == null || longName == null) return;
        var chosen = new SorterContourChoice { Index = pick.Index, X = PickInside.X, Y = PickInside.Y, Name = "PICK" };
        var replayed = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = drawing, Workspace = Path.Combine(dir, "ws"), Choices = { chosen } });
        var after = replayed.Parts[pick.Index];
        check(after is { Ready: true, ChosenManually: true, NeedsChoice: false } && Math.Abs(after.Width - 50) < 0.01 && Math.Abs(after.Height - 30) < 0.01 && after.Entities == 2,
            $"a replayed choice makes the part ready with the clicked contour and its hole ({after.Status}, {after.Width}×{after.Height}, {after.Entities} objects)");
        string output = Path.Combine(dir, "out");
        var export = SorterHostChild.Execute(new SorterRequest
        {
            Op = SorterRequest.ExportOp, Source = drawing, Workspace = Path.Combine(dir, "ws"), OutputFolder = output,
            Parts = { new SorterExportChoice { Index = 0, Name = "A1" }, new SorterExportChoice { Index = pick.Index, Name = "PICK" } }, Choices = { chosen }
        });
        var pickFile = export.Files.FirstOrDefault(f => f.Index == pick.Index)?.Path;
        int circles = pickFile != null && File.Exists(pickFile) ? netDxf.DxfDocument.Load(pickFile).Entities.Circles.Count() : -1;
        check(export.Files.Count == 2 && export.Failed.Count == 0 && circles == 1, $"export with the choice writes the chosen part with its hole ({export.Files.Count} files, {circles} circle, {string.Join(" | ", export.Failed.Select(f => f.Reason))})");
        var without = SorterHostChild.Execute(new SorterRequest
        {
            Op = SorterRequest.ExportOp, Source = drawing, Workspace = Path.Combine(dir, "ws"), OutputFolder = Path.Combine(dir, "out2"),
            Parts = { new SorterExportChoice { Index = pick.Index, Name = "PICK" } }
        });
        check(without.Files.Count == 0 && without.Failed.Count == 1, "without the replayed choice the part is not exported (it stays unresolved)");
        var badReplay = SorterHostChild.Execute(new SorterRequest
        {
            Op = SorterRequest.AnalyzeOp, Source = drawing, Workspace = Path.Combine(dir, "ws"),
            Choices = { new SorterContourChoice { Index = longName.Index, X = LongInside.X, Y = LongInside.Y, Name = "ABCDEFGHIJKLM" } }
        });
        check(badReplay.Failed.Count == 1 && badReplay.Failed[0].Reason.Contains("Nimi ei sobi") && !badReplay.Parts[longName.Index].Ready,
            $"a choice the Core refuses is reported with its reason ({badReplay.Failed.FirstOrDefault()?.Reason})");
    }

    // ── 3. The session (in-process engine): shapes, part-shapes, contour-at, choose ─────────────────────────────────
    static void Session(Action<bool, string> check, string dir, string drawing)
    {
        using var session = SorterSession.Start(null, 2048L * 1024 * 1024, TimeSpan.FromSeconds(60));
        var opened = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.OpenOp, Source = drawing, Workspace = Path.Combine(dir, "ws") });
        check(opened is { Ok: true, Analysis.Parts.Count: 4 }, $"session open answers like analyze ({opened?.Analysis?.Parts.Count} parts, {opened?.Error})");
        var shapes = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ShapesOp });
        check(shapes is { Ok: true, SupportsChoice: true, Labels.Count: 4, Extent.Length: 4 } && shapes.Shapes.Count == 5 && shapes.Extent![2] >= 330,
            $"shapes: the whole drawing (5 objects), 4 label points, the extent ({shapes?.Shapes.Count}, {string.Join(";", shapes?.Extent ?? Array.Empty<double>())})");
        var a1 = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.PartShapesOp, Index = 0 });
        check(a1 is { Ok: true, Shapes.Count: 1 }, $"part-shapes of A1: its contour ({a1?.Shapes.Count})");
        var hover = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ContourAtOp, X = PickInside.X, Y = PickInside.Y });
        var empty = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ContourAtOp, X = Nowhere.X, Y = Nowhere.Y });
        check(hover is { Ok: true, Shapes.Count: 2 } && empty is { Ok: true, Shapes.Count: 0 }, $"contour-at: the contour with its hole inside, nothing outside ({hover?.Shapes.Count}, {empty?.Shapes.Count})");
        int pick = opened!.Analysis!.Parts.First(p => p.Name == "PICK").Index, longIndex = opened.Analysis.Parts.First(p => p.Name == "ABCDEFGHIJKLM").Index;
        var onOther = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ChooseOp, Index = pick, X = B2Inside.X, Y = B2Inside.Y, Name = "PICK" });
        check(onOther is { Ok: false } && !string.IsNullOrWhiteSpace(onOther.Message) && onOther.Part is { Ready: false },
            $"choose on another part's contour is refused with the Core's reason ('{onOther?.Message}')");
        var longRefused = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ChooseOp, Index = longIndex, X = LongInside.X, Y = LongInside.Y, Name = "ABCDEFGHIJKLM" });
        var longOk = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ChooseOp, Index = longIndex, X = LongInside.X, Y = LongInside.Y, Name = "LN" });
        check(longRefused is { Ok: false } && longRefused.Message!.Contains("Nimi ei sobi") && longOk is { Ok: true, Part: { Ready: true, Name: "LN" } },
            $"the 13-character name is refused, the dialog's fixed name is used for the choice ({longRefused?.Message} / {longOk?.Part?.Name})");
        var ok = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ChooseOp, Index = pick, X = PickInside.X, Y = PickInside.Y, Name = "PICK" });
        var picked = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.PartShapesOp, Index = pick });
        check(ok is { Ok: true, Part: { Ready: true, ChosenManually: true } } && ok.Warnings.Any(w => w.StartsWith("PICK: kontuur valiti käsitsi")) && picked is { Shapes.Count: 2 },
            $"choose inside the free contour: ready (chosen manually), the Core's warning, part-shapes = contour + hole ({ok?.Part?.Status}, {picked?.Shapes.Count})");
    }

    // ── 4. The session as a child process (Calculaator.exe --sorter-host --session) ──────────────────────────────────
    static void Child(Action<bool, string> check, string dir, string drawing)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        if (!File.Exists(exe)) { check(false, "Calculaator.exe is next to the test (the sorter session is the program itself)"); return; }
        var session = SorterSession.Start(exe, 2048L * 1024 * 1024, TimeSpan.FromSeconds(60));
        try
        {
            var opened = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.OpenOp, Source = drawing, Workspace = Path.Combine(dir, "child") });
            check(opened is { Ok: true, Analysis.Parts.Count: 4 } && opened.Analysis.Engine.Contains(SorterSource.Commit),
                $"the child session opens the drawing ({opened?.Analysis?.Parts.Count} parts, {opened?.Error})");
            var clock = Stopwatch.StartNew();
            int hits = 0;
            for (int i = 0; i < 20; i++)
                if (Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ContourAtOp, X = PickInside.X + i * 0.5, Y = PickInside.Y }) is { Ok: true, Shapes.Count: 2 }) hits++;
            double ms = clock.Elapsed.TotalMilliseconds / 20;
            check(hits == 20 && ms < 250, $"hover answers stay fast in the child ({hits}/20, {ms:0} ms each)");
            var ok = Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ChooseOp, Index = opened!.Analysis!.Parts.First(p => p.Name == "PICK").Index, X = PickInside.X, Y = PickInside.Y, Name = "PICK" });
            check(ok is { Ok: true, Part.Ready: true } && session.IsAlive, $"choose in the child ({ok?.Message ?? ok?.Error})");
        }
        finally { session.Dispose(); }
        check(!session.IsAlive && Send(session, new SorterSessionRequest { Op = SorterSessionRequest.ShapesOp }) is { Ok: false }, "a closed session answers with an error, not a hang");
        var killed = SorterSession.Start(exe, 1024, TimeSpan.FromSeconds(30));
        var tooBig = Send(killed, new SorterSessionRequest { Op = SorterSessionRequest.OpenOp, Source = drawing, Workspace = Path.Combine(dir, "child") });
        check(tooBig is { Ok: false } && tooBig.Error!.Contains("MB") && !killed.IsAlive, $"a session over its memory limit is killed and says so ('{tooBig?.Error}')");
        killed.Dispose();
    }

    // ── 5. The dialog: preview, pick by click, Esc, live name check on the row waiting for a choice ──────────────────
    static void Dialog(Action<bool, string> check, string dir, string drawing)
    {
        var analysis = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = drawing, Workspace = Path.Combine(dir, "ws") });
        var dialog = new SortedPartsDialog { Workspace = Path.Combine(dir, "ws"), SessionFactory = () => SorterSession.Start(null, 2048L * 1024 * 1024, TimeSpan.FromSeconds(60)) };
        dialog.Load(new[] { (drawing, analysis) });
        try
        {
            var rows = dialog.Rows;
            var a1 = rows.First(r => r.Name == "A1");
            var pick = rows.First(r => r.LabelName == "PICK");
            var longRow = rows.First(r => r.LabelName == "ABCDEFGHIJKLM");
            check(!pick.CanSelect && pick.CanPick && pick.CanEdit && !pick.IsSelected && pick.NameError == null && longRow.NameError != null && longRow.NameError.Contains("13"),
                $"rows waiting for a choice: not tickable, choosable, name editable; the 13-character name is red before the choice ('{longRow.NameError}')");

            var grid = (System.Windows.Controls.DataGrid)typeof(SortedPartsDialog).GetField("_grid", NestSmokeData.Private)!.GetValue(dialog)!;
            dialog.Preview.Measure(new Size(400, 300)); dialog.Preview.Arrange(new Rect(0, 0, 400, 300));
            grid.SelectedItem = a1;
            NestSmokeData.PumpUntil(() => dialog.PreviewTask.IsCompleted, 30);
            check(dialog.PreviewTask.IsCompletedSuccessfully && dialog.Preview.HasDrawing && dialog.PreviewStateText == "",
                $"selecting a row shows the whole drawing with the part ('{dialog.PreviewStateText}')");

            ContourPickWindow? seen = null;
            StepImportHooks.ShowContourPick = window => { seen = window; window.Cancel(); return false; };
            check(!Wait(dialog.PickAsync(pick)) && seen != null && !pick.IsSelected && dialog.ChoicesFor(drawing).Count == 0, "Esc / cancel in the choice window changes nothing");

            bool hovered = false, refused = false;
            string refusal = "";
            StepImportHooks.ShowContourPick = window =>
            {
                var hover = window.HoverAsync(PickInside);
                NestSmokeData.PumpUntil(() => hover.IsCompleted, 30);
                hovered = window.Canvas.HasHover;
                var nothing = window.HoverAsync(Nowhere);
                NestSmokeData.PumpUntil(() => nothing.IsCompleted, 30);
                hovered &= !window.Canvas.HasHover;
                var wrong = window.ChooseAsync(B2Inside);
                NestSmokeData.PumpUntil(() => wrong.IsCompleted, 30);
                refused = wrong.IsCompletedSuccessfully && !wrong.Result && window.MessageText.Length > 0;
                refusal = window.MessageText;
                var right = window.ChooseAsync(PickInside);
                NestSmokeData.PumpUntil(() => right.IsCompleted, 30);
                return right.IsCompletedSuccessfully && right.Result;
            };
            bool picked = Wait(dialog.PickAsync(pick));
            check(hovered && refused, $"hover highlights the contour under the cursor; a click on another part stays open with the Core's reason ('{refusal}')");
            check(picked && pick.Ready && pick.IsSelected && pick.ChosenManually && pick.SizeText == "50 × 30" && dialog.ChoicesFor(drawing).Count == 1 && dialog.Confirm() == null,
                $"a successful click: the row is ready, ticked, has the chosen size and the choice is remembered for export ({pick.CoreStatus}, {pick.SizeText})");

            StepImportHooks.ShowContourPick = window =>
            {
                var t = window.ChooseAsync(LongInside);
                NestSmokeData.PumpUntil(() => t.IsCompleted, 30);
                return t.IsCompletedSuccessfully && t.Result;
            };
            check(!Wait(dialog.PickAsync(longRow)) && !longRow.IsSelected, "with a 13-character name the Core refuses the choice");
            longRow.Name = "LN";
            check(longRow.NameError == null, "the name check is live: a fixed name clears the red at once");
            check(Wait(dialog.PickAsync(longRow)) && longRow.IsSelected && dialog.ChoicesFor(drawing).Count == 2, "after the fix the contour can be chosen");
            longRow.Name = "A1";
            check(longRow.NameError != null && dialog.Confirm() != null, $"two ticked rows with the same name block Add ({longRow.NameError})");
            longRow.Name = "LN";
        }
        finally
        {
            StepImportHooks.ShowContourPick = null;
            dialog.CloseSession();
        }
    }

    // ── 6. „Lisa CAD”: the chosen contour reaches the calculation row (export replays it) ───────────────────────────
    static void Page(SmokeContext ctx, string dir, string drawing)
    {
        var check = ctx.Check;
        var savedRows = SharedState.CalcRows.ToList();
        string savedMachine = SharedState.SelectedMachineId;
        using var log = NestSmokeData.TemporaryLog();
        SharedState.SelectedMachineId = string.Empty;
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var rows = (ObservableCollection<CalcRowItem>)NestSmokeData.Get(calc, "_rows")!;
        rows.Clear();
        var messages = new List<string>();
        StepImportHooks.Message = (text, title, icon) => messages.Add(text);
        StepImportHooks.ConfirmUnits = read => true;
        StepImportHooks.SorterRoot = Path.Combine(dir, "sorter-root");
        StepImportHooks.ShowContourPick = window =>
        {
            var t = window.ChooseAsync(window.Title.Contains("PICK") ? PickInside : LongInside);
            NestSmokeData.PumpUntil(() => t.IsCompleted, 30);
            return t.IsCompletedSuccessfully && t.Result;
        };
        StepImportHooks.ShowSorterParts = dialog =>
        {
            var pick = dialog.Rows.First(r => r.LabelName == "PICK");
            var longRow = dialog.Rows.First(r => r.LabelName == "ABCDEFGHIJKLM");
            longRow.Name = "LN";
            bool both = Wait(dialog.PickAsync(pick)) & Wait(dialog.PickAsync(longRow));
            return both && dialog.Choose(SorterDialogChoice.Add);
        };
        var import = typeof(CalcPage).GetMethod("ImportCadFilesAsync", NestSmokeData.Private)!;
        try
        {
            Task<bool>? started = null;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,
                new Action(() => started = (Task<bool>)import.Invoke(calc, new object[] { new[] { drawing } })!));
            NestSmokeData.PumpUntil(() => started != null && started.IsCompleted, 180);
            var pickRow = rows.FirstOrDefault(r => r.Name == "PICK");
            var lnRow = rows.FirstOrDefault(r => r.Name == "LN");
            check(started is { IsCompletedSuccessfully: true, Result: true } && rows.Count == 4 && pickRow != null && lnRow != null,
                $"the two clicked parts are added with the ready ones: {string.Join(", ", rows.Select(r => $"{r.Name}/{r.Width}×{r.Height}"))}");
            check(pickRow != null && Math.Abs(pickRow.Width - 50) < 0.5 && Math.Abs(pickRow.Height - 30) < 0.5 && lnRow != null && Math.Abs(lnRow.Width - 40) < 0.5,
                "the calculation row has the size of the chosen contour (the export replayed the choice)");
            check(messages.Count == 0, $"no problem message ({string.Join(" | ", messages)})");
        }
        finally
        {
            StepImportHooks.Reset();
            SharedState.SelectedMachineId = savedMachine;
            rows.Clear();
            foreach (var r in savedRows) rows.Add(r);
        }
    }

    static void Naming(Action<bool, string> check)
    {
        string core = SorterHostChild.NameProblem("ABCDEFGHIJKLM")!;
        string saved = SharedState.Settings.Language;
        try
        {
            SharedState.Settings.Language = "en";
            string en = SorterNaming.Localize(core)!;
            string both = SorterNaming.Localize("nimi on 13 märki, lubatud 12; nimi lõpeb punkti või tühikuga")!;
            check(en == "the name has 13 characters, 12 allowed" && both == "the name has 13 characters, 12 allowed; the name ends with a dot or a space",
                $"the Core's name reasons are shown in English in the English view ('{en}' / '{both}')");
        }
        finally { SharedState.Settings.Language = saved; }
        check(SorterNaming.Localize(core) == core, "in the Estonian view the Core's reason stays as it is");
    }

    // ── 7. Screenshots off screen (ET and EN, 1366 px) for the review ───────────────────────────────────────────────
    static void Screenshots(Action<bool, string> check, string dir, string drawing)
    {
        string? output = Environment.GetEnvironmentVariable("CALCULAATOR_SORTER_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        string saved = SharedState.Settings.Language;
        try
        {
            foreach (string language in new[] { "et", "en" })
            {
                SharedState.Settings.Language = language;
                var analysis = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = drawing, Workspace = Path.Combine(dir, "ws") });
                var dialog = new SortedPartsDialog
                {
                    Workspace = Path.Combine(dir, "ws"), SessionFactory = () => SorterSession.Start(null, 2048L * 1024 * 1024, TimeSpan.FromSeconds(60)),
                    Width = 1366, Height = 740, Left = -30000, Top = -30000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual
                };
                dialog.Load(new[] { (drawing, analysis) });
                dialog.Show();
                try
                {
                    var pick = dialog.Rows.First(r => r.LabelName == "PICK");
                    StepImportHooks.ShowContourPick = window =>
                    {
                        window.Width = 1100; window.Height = 700; window.Left = -30000; window.Top = -30000; window.ShowActivated = false; window.ShowInTaskbar = false;
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Show();
                        NestSmokeData.PumpUntil(() => false, 0.5);
                        var hover = window.HoverAsync(PickInside);
                        NestSmokeData.PumpUntil(() => hover.IsCompleted, 30);
                        Save(window, Path.Combine(output, $"sorter_s2_pick_{language}_1100.png"));
                        var t = window.ChooseAsync(PickInside);
                        NestSmokeData.PumpUntil(() => t.IsCompleted, 30);
                        window.Close();
                        return t.IsCompletedSuccessfully && t.Result;
                    };
                    Wait(dialog.PickAsync(pick));
                    NestSmokeData.PumpUntil(() => dialog.PreviewTask.IsCompleted, 30);
                    NestSmokeData.PumpUntil(() => false, 0.5);
                    string file = Path.Combine(output, $"sorter_s2_dialog_{language}_1366.png");
                    Save(dialog, file);
                    check(File.Exists(file), $"screenshot {Path.GetFileName(file)}");
                }
                finally
                {
                    StepImportHooks.ShowContourPick = null;
                    dialog.Close();
                }
            }
        }
        finally { SharedState.Settings.Language = saved; }
    }

    static void Save(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        int w = (int)Math.Ceiling(content.ActualWidth), h = (int)Math.Ceiling(content.ActualHeight);
        var bitmap = new RenderTargetBitmap(Math.Max(w, 1), Math.Max(h, 1), 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    static SorterSessionResponse? Send(SorterSession session, SorterSessionRequest request)
    {
        var task = session.SendAsync(request);
        NestSmokeData.PumpUntil(() => task.IsCompleted, 90);
        return task.IsCompletedSuccessfully ? task.Result : null;
    }

    static bool Wait(Task<bool> task)
    {
        NestSmokeData.PumpUntil(() => task.IsCompleted, 90);
        return task.IsCompletedSuccessfully && task.Result;
    }

    // ── Synthetic drawing ───────────────────────────────────────────────────────────────────────────────────────────
    /// <summary>A1 (40×20, 5 mm) and B2 (30×20) ready; PICK and ABCDEFGHIJKLM are labels outside any contour, each next to a free contour
    /// (PICK: 50×30 with a hole, the long name: 40×30). Those two need a contour choice.</summary>
    static void WriteChoiceDrawing(string path)
    {
        var doc = new netDxf.DxfDocument();
        doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
        void Rect(double x, double y, double w, double h)
            => doc.Entities.Add(new netDxf.Entities.Polyline2D(new[] { new netDxf.Entities.Polyline2DVertex(x, y), new netDxf.Entities.Polyline2DVertex(x + w, y),
                new netDxf.Entities.Polyline2DVertex(x + w, y + h), new netDxf.Entities.Polyline2DVertex(x, y + h) }, true));
        void Label(double x, double y, string text) => doc.Entities.Add(new netDxf.Entities.MText(text, new netDxf.Vector2(x, y), 1.5));
        Rect(0, 0, 40, 20); Label(2, 18, "PART_NAME=A1\\PQUANTITY=2\\PTHICKNESS=5");
        Rect(100, 0, 50, 30); doc.Entities.Add(new netDxf.Entities.Circle(new netDxf.Vector2(135, 15), 5)); Label(100, 45, "PART_NAME=PICK\\PQUANTITY=1\\PTHICKNESS=5");
        Rect(200, 0, 40, 30); Label(200, 45, "PART_NAME=ABCDEFGHIJKLM\\PQUANTITY=1\\PTHICKNESS=5");
        Rect(300, 0, 30, 20); Label(302, 18, "PART_NAME=B2\\PQUANTITY=1\\PTHICKNESS=5");
        doc.Save(path);
    }
}
