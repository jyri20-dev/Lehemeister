using System.Security.Cryptography;
using System.Text.Json;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using netDxf;

static class DocumentExportChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Path.GetFullPath(Path.Combine("release", "document-validation", "task8-fixtures", Guid.NewGuid().ToString("N")[..8]));
        Directory.CreateDirectory(root);
        var service = new DocumentExportService();
        int ownPassed = 0, ownFailed = 0;
        void Case(string name, Func<bool> body)
        {
            bool success;
            try { success = body(); }
            catch (Exception ex) { Console.WriteLine("Task8 case error: " + ex.Message); success = false; }
            if (success) ownPassed++; else ownFailed++;
            check(success, name);
        }
        Case("export separates invariant thickness folders and nullable quantity filenames", () =>
        {
            var plan = service.Plan(root, [Draft("a", "Osa_A", 3, 2), Draft("b", "Osa_B", 2.5, null)], includeQuantity: true);
            return plan.IsValid && plan.Targets[0].RelativePath == Path.Combine("3mm", "Osa_A_2TK.dxf")
                && plan.Targets[1].RelativePath == Path.Combine("2.5mm", "Osa_B.dxf")
                && plan.Targets[1].PreparedPart!.Quantity == 1 && plan.Targets[1].Draft.Metadata.Quantity is null;
        });
        // Jüri 12: kogus failinimesse ainult valikul (vaikimisi väljas); puuduv kogus ei ole kunagi _1TK.
        Case("Jüri 12: quantity suffix is off by default and never invents _1TK", () =>
        {
            var off = service.Plan(root, [Draft("a", "Osa_A", 3, 2), Draft("b", "Osa_B", 3, null)]);
            var on = service.Plan(root, [Draft("a", "Osa_A", 3, 2), Draft("b", "Osa_B", 3, null)], includeQuantity: true);
            return off.IsValid && Path.GetFileName(off.Targets[0].RelativePath) == "Osa_A.dxf" && Path.GetFileName(off.Targets[1].RelativePath) == "Osa_B.dxf"
                && on.IsValid && Path.GetFileName(on.Targets[0].RelativePath) == "Osa_A_2TK.dxf" && Path.GetFileName(on.Targets[1].RelativePath) == "Osa_B.dxf";
        });
        // Jüri 11: paksuseta kinnitatud detail läheb kausta „Paksuseta”; kalkulatsiooni detail nõuab paksust.
        Case("Jüri 11: confirmed part without thickness exports to Paksuseta but not to calculation", () =>
        {
            var draft = Draft("c", "Osa_C", null, null);
            var plan = service.Plan(root, [draft]);
            bool calcRefused;
            try { new DocumentPartGeometry().MakeConfirmedPart(draft); calcRefused = false; }
            catch (InvalidOperationException) { calcRefused = true; }
            return plan.IsValid && plan.Targets[0].RelativePath == Path.Combine(DocumentExportService.NoThicknessFolder, "Osa_C.dxf")
                && plan.Targets[0].PreparedPart!.ThicknessMm == 0 && calcRefused
                && new DocumentPartGeometry().Validate(draft, requireThickness: false).Count == 0
                && new DocumentMetadataService().Validate(new("Osa_C", -1, null, null), requireThickness: false).Count == 1;
        });
        // Jüri 3: 12 märki kehtib nimele ja failinime põhiosale; laiend ja _2TK ei loe; nime ei lühendata vaikselt.
        Case("Jüri 3: injected 12-character rule blocks long names, ignores extension and quantity suffix", () =>
        {
            var named = new DocumentExportService(null, new(n => n.Replace('/', '-'), n => n.Length > 12 ? "nimi on " + n.Length + " märki" : null));
            var ok = named.Plan(root, [Draft("a", "ABCDEF/12345", 3, 25)], includeQuantity: true);
            var bad = named.Plan(root, [Draft("b", "ABCDEFGHIJKLM", 3, null)]);
            return ok.IsValid && Path.GetFileName(ok.Targets[0].RelativePath) == "ABCDEF-12345_25TK.dxf"
                && !bad.IsValid && bad.Targets[0].Errors.Any(e => e.StartsWith(DocumentExportService.NameRuleError, StringComparison.Ordinal))
                && bad.Targets[0].VisibleName == "ABCDEFGHIJKLM";
        });
        Case("export NFC name stays separate from sanitized Windows filename", () =>
        {
            var plan = service.Plan(root, [Draft("a", "O\u0303sa:A/?*<>|\\\"", 3, null)]);
            return plan.IsValid && plan.Targets[0].VisibleName == "Õsa:A/?*<>|\\\""
                && Path.GetFileName(plan.Targets[0].RelativePath) == "Õsa_A________.dxf";
        });
        foreach (string name in new[] { "", " ", "CON", "con.txt", "LPT9", "COM¹", "CONIN$", "detail.", "detail " })
            Case("export preflight refuses reserved empty or trailing Windows name: " + name, () => !service.Plan(root, [Draft("a", name, 3, 2)]).IsValid);
        foreach (var pair in new[] { ("Osa", "osa"), ("Õsa", "O\u0303sa"), ("Osa:A", "Osa?A") })
            Case("export detects full case/NFC/sanitization mapping collision: " + pair, () =>
            {
                string target = Path.Combine(root, "collision-" + Guid.NewGuid().ToString("N"));
                var plan = service.Plan(target, [Draft("a", pair.Item1, 3, null), Draft("b", pair.Item2, 3, null)]);
                var report = service.ExportAsync(plan, default).GetAwaiter().GetResult();
                return !plan.IsValid && plan.Targets.Length == 2 && plan.Errors.Length > 0
                    && !report.Completed && report.Results.Length == 2 && !Directory.Exists(target);
            });
        Case("export validates all drafts before any session is created", () =>
        {
            string target = Path.Combine(root, "invalid");
            var plan = service.Plan(target, [Draft("a", "Okay", 3, null), Draft("b", "Bad", 3, null) with { Confirmation = null }]);
            return !plan.IsValid && !service.ExportAsync(plan, default).GetAwaiter().GetResult().Completed && !Directory.Exists(target);
        });
        Case("export rechecks geometry/calibration authorization beyond fingerprint identity", () =>
        {
            var bad = Draft("a", "Part", 3, null) with { Constraints = [DocumentViewConstraint.Perspective] };
            bad = bad with { Confirmation = new(bad.Id, bad.Revision, DocumentStateFingerprint.Compute(bad)) };
            return bad.HasValidConfirmation && !service.Plan(root, [bad]).IsValid;
        });
        Case("export final mapping accepts 240 UTF16 units and rejects 241 without truncation", () =>
        {
            var draft = Draft("a", "Part😀", 3, null);
            var initial = service.Plan(root, [draft]);
            int fixedLength = initial.PreviewSessionName.Length + initial.Targets[0].RelativePath.Length + 2;
            string fit = Path.Combine(root, new string('x', 240 - fixedLength - root.Length - 1));
            var at = service.Plan(fit, [draft]); var over = service.Plan(fit + "x", [draft]);
            return at.IsValid && !over.IsValid && Path.Combine(at.Destination, at.PreviewSessionName, at.Targets[0].RelativePath).Length == 240
                && !Directory.Exists(fit) && over.Targets[0].VisibleName == "Part😀";
        });
        Case("export snapshot isolates mutable Part copies and caller lists", () =>
        {
            var drafts = new List<DocumentPartDraft> { Draft("a", "Immutable", 3, null) };
            var plan = service.Plan(root, drafts); var copy = plan.Targets[0].PreparedPart!;
            copy.Outlines[0][0] = new(999, 999); copy.SourceMeta.Clear(); copy.Name = "changed"; drafts.Clear();
            return plan.Targets.Length == 1 && plan.Targets[0].PreparedPart!.Name == "Immutable"
                && plan.Targets[0].PreparedPart!.Outlines[0][0] != new Point2D(999, 999)
                && plan.Targets[0].PreparedPart!.SourceMeta.ContainsKey("document_quantity");
        });
        Case("export writes then independently reopens each DXF and retains source/provenance", () =>
        {
            string source = Path.Combine(root, "synthetic-source.pdf"); File.WriteAllText(source, "synthetic source remains untouched");
            byte[] before = SHA256.HashData(File.ReadAllBytes(source));
            var plan = service.Plan(root, [Draft("a", "Osa_A", 3, 2), Draft("b", "Osa_A", 2.5, null)]);
            var report = service.ExportAsync(plan, default).GetAwaiter().GetResult();
            if (!report.Completed) return false;
            foreach (var result in report.Results)
            {
                var reread = DocumentDxfVerification.Read(result.FilePath);
                DocumentDxfVerification.Verify(plan.Targets.Single(t => t.Draft.Id == result.Draft.Id).PreparedPart!, reread, new());
                if (reread.Outlines.Count != 2 || reread.WidthMm != 10 || reread.HeightMm != 8) return false;
            }
            string saved = File.ReadAllText(report.ReportPath!);
            Console.WriteLine("Task8 real readback proof: " + report.SessionDirectory);
            return report.Results.All(r => r.WriterVerified && r.IndependentReadbackVerified)
                && before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))) && saved.Contains("Confirmation")
                && saved.Contains("VerificationOrigin") && saved.Contains("\"Quantity\":null")
                && !Directory.EnumerateFiles(report.SessionDirectory!, "*.tmp*", SearchOption.AllDirectories).Any();
        });
        Case("same plan repeated concurrently reserves different sessions and never overwrites", () =>
        {
            var plan = service.Plan(root, [Draft("a", "Repeat", 3, null)]);
            var reports = Task.WhenAll(service.ExportAsync(plan, default), service.ExportAsync(plan, default)).GetAwaiter().GetResult();
            if (reports.Any(r => !r.Completed)) return false;
            var before = reports.Select(r => SHA256.HashData(File.ReadAllBytes(r.Results[0].FilePath))).ToArray();
            var again = service.ExportAsync(plan, default).GetAwaiter().GetResult();
            return again.Completed && reports.Select(r => r.SessionDirectory).Append(again.SessionDirectory).Distinct().Count() == 3
                && reports.Select((r, i) => before[i].SequenceEqual(SHA256.HashData(File.ReadAllBytes(r.Results[0].FilePath)))).All(x => x);
        });
        Case("partial real I/O failure preserves verified output and truthful per-detail report", () =>
        {
            var exporter = new DocumentExportService(new Observer(r =>
            {
                if (r.Draft.Id == "a" && r.Status == DocumentExportPartStatus.Verified)
                    Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(r.FilePath)!, "Second.dxf"));
            }));
            var plan = exporter.Plan(root, [Draft("a", "First", 3, null), Draft("b", "Second", 3, null)]);
            var report = exporter.ExportAsync(plan, default).GetAwaiter().GetResult();
            return !report.Completed && report.Results.Length == 2 && report.Results[0].Status == DocumentExportPartStatus.Verified
                && File.Exists(report.Results[0].FilePath) && report.Results[1].Status == DocumentExportPartStatus.Failed
                && !report.Results[1].IndependentReadbackVerified && report.Results[1].Error is not null && File.Exists(report.ReportPath)
                && !Directory.EnumerateFiles(report.SessionDirectory!, "*.tmp*", SearchOption.AllDirectories).Any();
        });
        Case("cancellation before reservation creates nothing and never reports completion", () =>
        {
            string target = Path.Combine(root, "cancelled"); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            var report = service.ExportAsync(service.Plan(target, [Draft("a", "Cancel", 3, null)]), cancellation.Token).GetAwaiter().GetResult();
            return !report.Completed && report.Cancelled && report.Results.Single().Status == DocumentExportPartStatus.Cancelled && !Directory.Exists(target);
        });
        Case("mid-export cancellation preserves first verification and reports remaining cancellation", () =>
        {
            using var cancellation = new CancellationTokenSource();
            var exporter = new DocumentExportService(new Observer(_ => cancellation.Cancel()));
            var report = exporter.ExportAsync(exporter.Plan(root, [Draft("a", "One", 3, null), Draft("b", "Two", 3, null)]), cancellation.Token).GetAwaiter().GetResult();
            return !report.Completed && report.Cancelled && report.Results[0].Status == DocumentExportPartStatus.Verified
                && report.Results[1].Status == DocumentExportPartStatus.Cancelled && File.Exists(report.ReportPath);
        });
        Case("observer exception cannot erase already verified output", () =>
        {
            var exporter = new DocumentExportService(new Observer(_ => throw new InvalidOperationException("observer failure")));
            var report = exporter.ExportAsync(exporter.Plan(root, [Draft("a", "Observer", 3, null)]), default).GetAwaiter().GetResult();
            return report.Results.Single().Status == DocumentExportPartStatus.Verified && File.Exists(report.Results[0].FilePath)
                && report.Errors.Any(e => e.Contains("observer", StringComparison.OrdinalIgnoreCase)) && File.Exists(report.ReportPath);
        });
        Case("report persistence failure is not misreported as a completed session", () =>
        {
            var exporter = new DocumentExportService(new Observer(r =>
            {
                string session = Path.GetDirectoryName(Path.GetDirectoryName(r.FilePath)!)!;
                Directory.CreateDirectory(Path.Combine(session, "report.json"));
            }));
            var report = exporter.ExportAsync(exporter.Plan(root, [Draft("a", "Report", 3, null)]), default).GetAwaiter().GetResult();
            return !report.Completed && report.Results.Single().Status == DocumentExportPartStatus.Verified
                && report.Errors.Any(e => e.Contains("Report could not be saved")) && !File.Exists(report.ReportPath)
                && !Directory.EnumerateFiles(report.SessionDirectory!, "*.tmp*", SearchOption.AllDirectories).Any();
        });
        Case("session reservation failure reports every requested part without changing blocking file", () =>
        {
            string destination = Path.Combine(root, "blocked-after-plan");
            var plan = service.Plan(destination, [Draft("a", "Blocked", 3, null)]);
            File.WriteAllText(destination, "preserve me");
            var report = service.ExportAsync(plan, default).GetAwaiter().GetResult();
            return !report.Completed && report.SessionDirectory is null && report.Results.Single().Status == DocumentExportPartStatus.Failed
                && File.ReadAllText(destination) == "preserve me";
        });
        VerificationCases(Case, root);
        Console.WriteLine($"Task8 export checks: {ownPassed} passed, {ownFailed} failed.");
    }

    private static void VerificationCases(Action<string, Func<bool>> run, string root)
    {
        run("independent verification accepts exact rings and CUT/ENGRAVE separation", () =>
        {
            var part = Shape(); string path = Path.Combine(root, "roles.dxf"); PreparedDxfExportService.Export(path, [part]);
            var reread = DocumentDxfVerification.Read(path);
            return Accept(part, reread, new()) && reread.Outlines.Count == 2 && reread.OpenCutPaths.Count == 1 && reread.EngravingPaths.Count == 1;
        });
        run("legacy prepared writer still overwrites its existing target for older flows", () =>
        {
            string path = Path.Combine(root, "legacy-overwrite.dxf"); var before = Shape();
            PreparedDxfExportService.Export(path, [before]);
            var after = Shape(); after.EngravingPaths[0].Points[0] = new(.25, 2);
            PreparedDxfExportService.Export(path, [after]);
            return Accept(after, DocumentDxfVerification.Read(path), new()) && !Accept(before, DocumentDxfVerification.Read(path), new());
        });
        run("independent reopen rejects deliberately altered on-disk coordinates", () =>
        {
            var part = Shape(); string path = Path.Combine(root, "altered.dxf"); PreparedDxfExportService.Export(path, [part]);
            var doc = DxfDocument.Load(path); doc.Entities.Polylines2D.First().Vertexes[0].Position = new(0.25, 0.5); doc.Save(path);
            return !Accept(part, DocumentDxfVerification.Read(path), new());
        });
        run("independent reopen refuses added paper-space drawing geometry", () =>
        {
            string path = Path.Combine(root, "paper-tamper.dxf"); PreparedDxfExportService.Export(path, [Shape()]);
            var document = DxfDocument.Load(path);
            document.Entities.ActiveLayout = document.Layouts.First(l => l.IsPaperSpace).Name;
            document.Entities.Add(new netDxf.Entities.Line(new Vector2(0, 0), new Vector2(3, 4)));
            document.Save(path);
            try { DocumentDxfVerification.Read(path); return false; } catch (InvalidDataException) { return true; }
        });
        foreach (string gate in new[] { "coordinate", "bounds", "area" })
            foreach (string label in new[] { "below", "at", "above" })
                run($"v1 default {gate} absolute tolerance {label} near zero", () =>
                {
                    double tolerance = gate == "coordinate" ? 1e-7 : gate == "bounds" ? 1e-6 : 1e-5;
                    var a = new Part { Outlines = [[new(0, 0), new(tolerance, 0), new(0, 2)]] }; var b = Copy(a);
                    double endpoint = tolerance * 2;
                    b.Outlines[0][1] = new(label == "below" ? Math.BitDecrement(endpoint) : label == "above" ? Math.BitIncrement(endpoint) : endpoint, 0);
                    var policy = new DocumentDxfTolerancePolicy { CoordinateRelative = 0, BoundsRelative = 0, AreaRelative = 0 };
                    if (gate != "coordinate") policy = policy with { CoordinateAbsoluteMm = 10 };
                    if (gate != "bounds") policy = policy with { BoundsAbsoluteMm = 10 };
                    if (gate != "area") policy = policy with { AreaAbsoluteMm2 = 10 };
                    return Accept(a, b, policy) == (label != "above");
                });
        foreach (string gate in new[] { "bounds", "area" })
            foreach (string label in new[] { "below", "at", "above" })
                run($"independent {gate} tolerance {label} at large magnitude", () =>
                {
                    var a = new Part { Outlines = [[new(0, 0), new(1073741824, 0), new(0, 2)]] }; var b = Copy(a);
                    double endpoint = 1073741824 + .125;
                    b.Outlines[0][1] = new(label == "below" ? Math.BitDecrement(endpoint) : label == "above" ? Math.BitIncrement(endpoint) : endpoint, 0);
                    var policy = new DocumentDxfTolerancePolicy { CoordinateAbsoluteMm = 10, CoordinateRelative = 0,
                        BoundsAbsoluteMm = gate == "bounds" ? .125 : 10, BoundsRelative = 0,
                        AreaAbsoluteMm2 = gate == "area" ? .125 : 10, AreaRelative = 0 };
                    return Accept(a, b, policy) == (label != "above");
                });
        run("independent verification rejects lost holes layer-role changes and closure changes", () =>
        {
            var expected = Shape(); var missing = Copy(expected); missing.Outlines.RemoveAt(1);
            var swapped = Copy(expected); swapped.EngravingPaths.Add(swapped.OpenCutPaths[0]); swapped.OpenCutPaths.Clear();
            var open = Copy(expected); open.EngravingPaths[0].Closed = true;
            return !Accept(expected, missing, new()) && !Accept(expected, swapped, new()) && !Accept(expected, open, new());
        });
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            run("independent verification refuses nonfinite geometry: " + bad, () =>
            {
                var altered = Shape(); altered.Outlines[0][0] = new(bad, 0); return !Accept(Shape(), altered, new());
            });
        foreach (string magnitude in new[] { "zero", "large" })
            foreach (string label in new[] { "below", "at", "above" })
                run($"coordinate tolerance {label} near {magnitude}", () =>
                {
                    var a = Shape(); var b = Copy(a); var policy = new DocumentDxfTolerancePolicy();
                    double endpoint;
                    if (magnitude == "zero") endpoint = 1e-7;
                    else
                    {
                        a.EngravingPaths[0].Points[0] = new(1073741824, 2);
                        endpoint = 1073741824 + 0.125;
                        policy = policy with { CoordinateAbsoluteMm = .125, CoordinateRelative = 0 };
                    }
                    double value = label == "below" ? Math.BitDecrement(endpoint) : label == "above" ? Math.BitIncrement(endpoint) : endpoint;
                    b.EngravingPaths[0].Points[0] = new(value, 2);
                    // At zero, relative tolerance must be disabled to exercise the exact absolute endpoint.
                    if (magnitude == "zero") policy = policy with { CoordinateRelative = 0 };
                    return Accept(a, b, policy) == (label != "above");
                });
        foreach (string gate in new[] { "bounds", "area" })
            foreach (string label in new[] { "below", "at", "above" })
                run($"independent {gate} absolute tolerance {label} boundary", () =>
                {
                    double value = label == "below" ? Math.BitDecrement(.25) : label == "above" ? Math.BitIncrement(.25) : .25;
                    var a = new Part { Outlines = [[new(0, 0), new(.125, 0), new(0, 2)]] }; var b = Copy(a);
                    b.Outlines[0][1] = new(value, 0);
                    var policy = new DocumentDxfTolerancePolicy { CoordinateAbsoluteMm = 10, CoordinateRelative = 0,
                        BoundsAbsoluteMm = gate == "bounds" ? .125 : 10, BoundsRelative = 0,
                        AreaAbsoluteMm2 = gate == "area" ? .125 : 10, AreaRelative = 0 };
                    return Accept(a, b, policy) == (label != "above");
                });
        foreach (string gate in new[] { "coordinate", "bounds", "area" })
            foreach (string label in new[] { "below", "at", "above" })
                run($"independent {gate} relative tolerance {label} endpoint", () =>
                {
                    double actual = label == "below" ? Math.BitDecrement(2.0) : label == "above" ? Math.BitIncrement(2.0) : 2.0;
                    var a = new Part { Outlines = [[new(0, 0), new(1, 0), new(1, 2), new(0, 2)]] }; var b = Copy(a);
                    b.Outlines[0][1] = new(actual, 0); b.Outlines[0][2] = new(actual, 2);
                    var policy = new DocumentDxfTolerancePolicy {
                        CoordinateAbsoluteMm = gate == "coordinate" ? 0 : 10, CoordinateRelative = gate == "coordinate" ? .5 : 0,
                        BoundsAbsoluteMm = gate == "bounds" ? 0 : 10, BoundsRelative = gate == "bounds" ? .5 : 0,
                        AreaAbsoluteMm2 = gate == "area" ? 0 : 10, AreaRelative = gate == "area" ? .5 : 0 };
                    return Accept(a, b, policy) == (label != "above");
                });
        foreach (double bad in new[] { -1.0, double.NaN, double.PositiveInfinity })
            run("invalid tolerance policy refused: " + bad, () => !Accept(Shape(), Shape(), new() { BoundsAbsoluteMm = bad }));
    }

    private static DocumentPartDraft Draft(string id, string name, double? thickness, int? quantity)
    {
        var draft = new DocumentPartDraft { Id = id, PageId = "page", ViewId = "view", SourceSha256 = "synthetic-sha",
            SourceStateFingerprint = "synthetic-page-state", Revision = 1, SourceUnit = DocumentSourceUnit.PdfPoint,
            Metadata = new(name, thickness, quantity, null), WorkArea = new(0, 0, 10, 8),
            Outer = DocumentRing.Create("outer", [new(0, 0), new(10, 0), new(10, 8), new(0, 8)], true, DocumentRingRole.Outer, DocumentOrigin.PdfVector),
            HoleCandidates = [DocumentRing.Create("hole", [new(2, 2), new(3, 2), new(3, 3), new(2, 3)], true, DocumentRingRole.Hole, DocumentOrigin.PdfVector)] };
        string fingerprint = DocumentStateFingerprint.ComputeCalibrationInputs(draft);
        draft = draft with { Calibration = new() { OperatorConfirmed = true, EvidenceFingerprint = fingerprint,
            Decision = new() { Status = DocumentScaleStatus.Suggested, MmPerSourceUnit = 1, StateFingerprint = fingerprint } } };
        return draft with { Confirmation = new(id, draft.Revision, DocumentStateFingerprint.Compute(draft)) };
    }
    private static Part Shape() => new() { WidthMm = 10, HeightMm = 8,
        Outlines = [[new(0, 0), new(10, 0), new(10, 8), new(0, 8)], [new(2, 2), new(3, 2), new(3, 3), new(2, 3)]],
        OpenCutPaths = [new() { Points = [new(5, 3), new(6, 3)] }],
        EngravingPaths = [new() { Points = [new(0, 2), new(1, 2)] }] };
    private static Part Copy(Part part) => JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(part))!;
    private static bool Accept(Part a, Part b, DocumentDxfTolerancePolicy policy)
    {
        try { DocumentDxfVerification.Verify(a, b, policy); return true; }
        catch (InvalidDataException) { return false; }
        catch (ArgumentException) { return false; }
    }
    private sealed class Observer(Action<DocumentExportPartResult> action) : IProgress<DocumentExportPartResult>
    {
        public void Report(DocumentExportPartResult value) => action(value);
    }
}
