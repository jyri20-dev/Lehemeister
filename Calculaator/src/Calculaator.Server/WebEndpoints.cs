using System.Diagnostics;
using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Infrastructure.Services.Monitor;
using FinestSteelCalculator.App.Wpf.Services;

namespace Calculaator.Server;

public static class WebEndpoints
{
    public sealed record Login(string Username, string Password);
    public static void Map(WebApplication app, string dataDir, WebSessions sessions, Func<string, string, UserView?> checkPassword)
    {
        var data = new WebData(dataDir);
        var jobs = new WebJobs(data, app.Services.GetRequiredService<ILogger<WebJobs>>());
        app.Lifetime.ApplicationStopping.Register(jobs.CancelAll);
        app.MapPost("/api/web/login", (HttpContext context, Login login) =>
        {
            if (!WebSessions.IsSecureConnection(context) || !WebSessions.SameOrigin(context)) return Results.StatusCode(403);
            var user = login.Username == null || login.Password == null ? null : checkPassword(login.Username, login.Password);
            if (login.Username == null || login.Password == null || login.Username.Length > 100 || login.Password.Length > 500 || user == null)
                return Results.Json(new { error = "Kasutaja või parool on vale." }, statusCode: 401);
            var previous = sessions.Find(context); if (previous != null) jobs.CancelOwner(previous.Id);
            sessions.Remove(context);
            var session = sessions.Create(context, user!);
            return Results.Ok(new { user = session.User, role = session.Role, csrf = session.Csrf, expires = session.Expires });
        }).RequireRateLimiting("login");
        app.MapGet("/api/web/session", (HttpContext context) =>
        {
            var session = sessions.Find(context)!;
            return Results.Ok(new { user = session.User, role = session.Role, csrf = session.Csrf, expires = session.Expires });
        });
        app.MapPost("/api/web/logout", (HttpContext context) =>
        { jobs.CancelOwner(sessions.Find(context)!.Id); sessions.Remove(context); return Results.Ok(); });
        var group = app.MapGroup("/api/web");
        group.AddEndpointFilter(async (invocation, next) =>
        {
            try { return await next(invocation); }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            { return Results.BadRequest(new { error = ex.Message }); }
            catch (OperationCanceledException) { return Results.Json(new { error = "Tegevus katkestatud." }, statusCode: 499); }
            catch (Exception ex)
            { app.Logger.LogError(ex, "Web request failed"); return Results.Json(new { error = "Tegevus ebaõnnestus. Kontrolli peaarvuti serverit." }, statusCode: 500); }
        });
        group.MapGet("/catalog", async (CancellationToken ct) =>
        {
            var snapshot = await data.LoadAsync(ct);
            return Results.Ok(new
            {
                version = typeof(WebWork).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?", company = snapshot.Settings.CompanyName,
                machines = snapshot.Machines.Select(m => new { m.Id, m.Name, m.BedWidthMm, m.BedHeightMm, m.TwinLine }),
                materials = snapshot.Materials.Select(m => new { m.Key, m.Group, m.GroupLabel, grade = MaterialSelection.DisplayGrade(m), m.ThicknessMm, m.SheetSizes }),
                clients = snapshot.Clients.Select(c => new { c.Id, c.Name }),
                gap = snapshot.Settings.MinPartSpacing, margin = snapshot.Settings.EdgeMarginThin
            });
        });
        group.MapPost("/calculate", async (WebWork work, CancellationToken ct) =>
        {
            var snapshot = await data.LoadAsync(ct); WebCalculation.Validate(work, snapshot);
            await jobs.ComputeGate.WaitAsync(ct);
            try
            {
                var timer = Stopwatch.StartNew();
                var result = await Task.Run(() => WebCalculation.Calculate(work, snapshot), ct);
                return Results.Ok(result with { ComputeSeconds = timer.Elapsed.TotalSeconds });
            }
            finally { jobs.ComputeGate.Release(); }
        });
        group.MapPost("/import-dxf", async (HttpRequest request, CancellationToken ct) =>
        {
            var name = Uri.UnescapeDataString(request.Headers["X-File-Name"].ToString());
            if (!name.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase)) return Results.BadRequest(new { error = "Vali DXF-fail." });
            if (request.ContentLength is null or <= 0 or > 20_000_000) return Results.BadRequest(new { error = "DXF-fail võib olla kuni 20 MB." });
            var path = Path.Combine(Path.GetTempPath(), "CalculaatorWeb-" + Guid.NewGuid().ToString("N") + ".dxf");
            await jobs.ComputeGate.WaitAsync(ct);
            try
            {
                await using (var output = File.Create(path)) await request.Body.CopyToAsync(output, ct);
                if (new FileInfo(path).Length > 20_000_000) throw new ArgumentException("DXF-fail on liiga suur.");
                var parsed = await new DxfImportService().ParseAsync(path, new DxfImportOptions(1.0), ct);
                if (parsed.IsBlocked) return Results.BadRequest(new { error = string.Join(" ", parsed.Diagnostics.Where(d => d.Severity == ImportSeverity.Blocking).Select(d => d.Message)) });
                var part = parsed.Part; part.Name = Path.GetFileNameWithoutExtension(name); part.FilePath = "";
                part.SourceMeta = new Dictionary<string, object> { ["net_area_mm2"] = NestGeometry.NetArea(part) };
                if (part.Outlines.Sum(r => r.Count) > 100_000) throw new ArgumentException("Joonises on veebivaate jaoks liiga palju kontuuripunkte.");
                return Results.Ok(new { part, warnings = parsed.Diagnostics.Where(d => d.Severity == ImportSeverity.Warning).Select(d => d.Message).ToList() });
            }
            finally { jobs.ComputeGate.Release(); if (File.Exists(path)) File.Delete(path); }
        }).DisableAntiforgery(); // A raw DXF body; the session middleware checks the CSRF header and Origin.
        group.MapPost("/jobs", async (HttpContext context, WebWork work, CancellationToken ct) =>
        {
            var job = await jobs.StartAsync(sessions.Find(context)!.Id, work, ct);
            return Results.Accepted("/api/web/jobs/" + job.Id, new { id = job.Id });
        });
        group.MapGet("/jobs/{id}", (HttpContext context, string id) =>
        {
            var job = jobs.Find(id, sessions.Find(context)!.Id); if (job == null) return Results.NotFound();
            lock (job.Gate) return Results.Ok(new { job.Id, job.State, job.Message, job.Placed, result = job.Result });
        });
        group.MapPost("/jobs/{id}/stop", (HttpContext context, string id) =>
        {
            var job = jobs.Find(id, sessions.Find(context)!.Id); if (job == null) return Results.NotFound();
            job.Stop.Cancel(); return Results.Ok();
        });
        group.MapPost("/jobs/{id}/cancel", (HttpContext context, string id) =>
        {
            var job = jobs.Find(id, sessions.Find(context)!.Id); if (job == null) return Results.NotFound();
            job.Cancel.Cancel(); return Results.Ok();
        });
        group.MapGet("/jobs/{id}/export/{format}", (HttpContext context, string id, string format) =>
        {
            var job = jobs.Find(id, sessions.Find(context)!.Id); if (job == null) return Results.NotFound();
            if (job.Result?.Complete != true || job.Sheets == null) return Results.BadRequest(new { error = "Eksportimiseks peab kogu töö olema paigutatud." });
            if (format is not ("dxf" or "xlsx")) return Results.NotFound();
            var path = Path.Combine(Path.GetTempPath(), "CalculaatorExport-" + Guid.NewGuid().ToString("N") + "." + format);
            try
            {
                if (format == "dxf") NestingDxfExportService.Export(path, job.Sheets, job.Work.ClientName, job.Result.MaterialName, DateTime.Now);
                else
                {
                    var machine = job.Snapshot.Machines.First(m => m.Id == job.Work.MachineId);
                    var document = MonitorSheetWriter.FromNest(job.Sheets, job.Work.Parts, job.Snapshot.Materials, machine, job.Work.ClientName);
                    // 2.7.37: veeru B praak % töö enda jäägireegliga (sama mis töölaual).
                    document.Trim = new FinestSteelCalculator.Core.Geometry.NestTrimRule(job.Work.TrimValue, job.Work.Gap, job.Snapshot.Settings.NestMinRemnantMm);
                    if (job.Snapshot.Settings.HumanFactorInMonitor) MonitorSheetWriter.ApplyHumanFactor(document, machine, job.Snapshot.HumanFactor);
                    new MonitorXlsxFileExporter().WriteFile(document, path);
                }
                var client = FileName(job.Work.ClientName); var material = FileName(job.Result.MaterialName);
                return Results.File(File.ReadAllBytes(path), format == "dxf" ? "application/dxf" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    $"{client}_{material}_{DateTime.Now:yyyy-MM-dd}.{format}");
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        });
    }
    private static string FileName(string value) => new string((value ?? "").Take(100).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
}
