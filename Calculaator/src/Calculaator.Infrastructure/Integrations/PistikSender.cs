namespace FinestSteelCalculator.Infrastructure.Integrations;

/// <summary>Eelkontrolli tulemus: Monitorist leitud id-d, mida saatmine kasutab, ja leiud.</summary>
public sealed class PistikCheck
{
    public Dictionary<string, long> WorkCenterIds { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> MaterialPartIds { get; } = new(StringComparer.Ordinal);
    public long UnitId { get; set; }
    public long? FilePathId { get; set; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool CanSend => Errors.Count == 0;
}

/// <summary>Saatmise tulemus. <see cref="Failure"/> ≠ null: saatmine katkes – <see cref="Log"/> ütleb, mis on Monitoris juba loodud.</summary>
public sealed class PistikResult
{
    public long QuoteId { get; set; }
    public string? QuoteNumber { get; set; }
    public List<string> CreatedArticles { get; } = new();
    public List<string> Log { get; } = new();
    /// <summary>Kõrvalandmete (kaal, planeerimisinfo, joonised) vead, mille järel saatmine jätkus.</summary>
    public int Warnings { get; set; }
    /// <summary>Loomise käsule ei tulnud vastust: kirje võib Monitoris olemas olla, kuigi id-d ei saadud.</summary>
    public bool Uncertain { get; set; }
    public string? Failure { get; set; }
}

/// <summary>
/// 2.7.36 Pistik: eelkontroll ja saatmine Monitori samas järjekorras nagu endine pistik (tkinker_app.py, monitor_queue.py).
/// Eelkontroll ainult loeb. Saatmine loob pakkumise ja iga detaili kohta artikli koos ettevalmistusega; kui midagi ebaõnnestub,
/// jääb juba loodu Monitori alles (tagasivõtmist API ei paku) ja tulemus ütleb täpselt, mis loodi ja kus katkes.
/// </summary>
public static class PistikSender
{
    /// <summary>Kontrollib Monitorist: töökeskused, materjali artiklid (kirjelduse järgi, täpselt üks), ühik, failitee; hoiatab, kui sama
    /// kirjeldusega detail on juba olemas. Otsib joonised kaustast (<see cref="PistikFiles"/>) ja kirjutab need plaani.</summary>
    public static async Task<PistikCheck> CheckAsync(MonitorErpClient client, PistikPlan plan, PistikSettings settings, string customerName,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(plan);
        var check = new PistikCheck();
        check.Errors.AddRange(plan.Errors);

        progress?.Report("Kontrollin töökeskusi…");
        foreach (string code in plan.Parts.SelectMany(p => p.Operations).Select(o => o.WorkCenter).Distinct(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (await client.FindWorkCenterAsync(code, ct).ConfigureAwait(false) is { } wc) check.WorkCenterIds[code] = wc.Id;
            else check.Errors.Add($"Töökeskust {code} ei ole Monitoris.");
        }

        progress?.Report("Kontrollin materjale…");
        foreach (string material in plan.Parts.Select(p => p.Material).Distinct(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var found = await client.FindPartsByDescriptionAsync(material, ct).ConfigureAwait(false);
            if (found.Count == 1) check.MaterialPartIds[material] = found[0].Id;
            else check.Errors.Add(found.Count == 0
                ? $"Materjali „{material}” ei ole Monitori artiklite hulgas (otsitakse kirjelduse järgi)."
                : $"Materjal „{material}” ei ole Monitoris unikaalne: sama kirjeldusega on mitu artiklit.");
        }

        progress?.Report("Kontrollin detaile…");
        foreach (var part in plan.Parts)
        {
            ct.ThrowIfCancellationRequested();
            part.Note = "";
            if (await client.FindPartAsync(part.ArticleNumber, ct).ConfigureAwait(false) != null)
                check.Errors.Add($"Artiklinumber {part.ArticleNumber} on Monitoris juba olemas: sama tööjaama tähte kasutab täna ka mõni teine arvuti või selle arvuti päeva loendur on kadunud (uus Windowsi kasutaja, kustutatud seadete fail). Muuda Pistiku seadetes tööjaama täht ja salvesta.");
            var same = await client.FindPartsByDescriptionAsync(part.PartName, ct).ConfigureAwait(false);
            if (same.Count > 0)
            {
                part.Note = $"sama kirjeldusega artikkel on Monitoris juba olemas ({same[0].PartNumber})";
                check.Warnings.Add($"Detail „{part.PartName}”: sama kirjeldusega artikkel on Monitoris juba olemas ({same[0].PartNumber}). Saatmisel luuakse uus artikkel {part.ArticleNumber}.");
            }
        }

        progress?.Report("Kontrollin ühikut ja jooniste asukohta…");
        if (await client.FindUnitAsync(settings.UnitCode, ct).ConfigureAwait(false) is { } unit) check.UnitId = unit.Id;
        else check.Errors.Add($"Ühikut „{settings.UnitCode}” ei ole Monitoris (Pistiku seaded: ühiku kood).");

        foreach (var part in plan.Parts) part.DrawingFiles.Clear();
        if (string.IsNullOrWhiteSpace(settings.FilesPath))
            check.Warnings.Add("Jooniste kaust on Pistiku seadetes määramata: jooniseid artiklitele ei lingita.");
        else
        {
            string folder = PistikFiles.ClientFolder(settings.FilesPath, customerName);
            Dictionary<string, List<string>> files;
            try { files = await Task.Run(() => PistikFiles.Find(settings.FilesPath, customerName, plan.Parts.Select(p => p.PartName).ToList(), ct), ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                files = new();
                check.Warnings.Add($"Jooniste kausta {folder} ei saanud lugeda: {ex.Message}");
            }
            if (!Directory.Exists(folder)) check.Warnings.Add($"Kliendi jooniste kausta ei ole: {folder}. Jooniseid ei lingita.");
            foreach (var part in plan.Parts)
                if (files.TryGetValue(part.PartName, out var list)) part.DrawingFiles.AddRange(list);
            if (plan.Parts.Any(p => p.DrawingFiles.Count > 0))
            {
                if (await client.FindFilePathAsync(settings.FilesDescription, ct).ConfigureAwait(false) is { } path) check.FilePathId = path.Id;
                else check.Errors.Add($"Monitoris ei ole failiteed kirjeldusega „{settings.FilesDescription}”.");
            }
        }
        return check;
    }

    /// <summary>Saadab plaani Monitori. Järjekord detaili kohta nagu endisel pistikul: artikkel + ettevalmistus → kaal → planeerimisinfo →
    /// operatsioonid ja ajad → materjalirida → pakkumise rida → revisjon ja joonised. Lõpus loetakse pakkumise number.</summary>
    public static async Task<PistikResult> SendAsync(MonitorErpClient client, PistikPlan plan, PistikCheck check, PistikSettings settings, long customerId,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (!plan.CanSend || !check.CanSend) throw new MonitorErpException("Eelkontrollis on vigu – saata ei saa.");
        if (customerId <= 0) throw new MonitorErpException("Vali Monitori klient.");
        var result = new PistikResult();
        string step = "Pakkumise loomine";
        try
        {
            progress?.Report("Loon pakkumise…");
            result.QuoteId = await client.CreateEmptyQuoteAsync(customerId, ct).ConfigureAwait(false);
            result.Log.Add($"Pakkumine loodud (id {result.QuoteId}).");

            int index = 0;
            foreach (var part in plan.Parts)
            {
                index++;
                progress?.Report($"Saadan {index}/{plan.Parts.Count}: {part.ArticleNumber} {part.PartName}…");
                step = $"Artikli {part.ArticleNumber} ({part.PartName}) loomine";
                long partId = await client.CreatePreparationAsync(part.ArticleNumber, part.PartName, check.UnitId, ct).ConfigureAwait(false);
                result.CreatedArticles.Add(part.ArticleNumber);
                result.Log.Add($"Artikkel {part.ArticleNumber} loodud: {part.PartName} (id {partId}).");

                // Kaal, planeerimisinfo ja joonised on kõrvalandmed: viga läheb logisse hoiatusena ja saatmine jätkub (nagu endises pistikus).
                // Artikkel, operatsioonid, materjalirida ja pakkumise rida on töö sisu: nende viga katkestab.
                try { await client.SetPartWeightAsync(partId, part.NetWeightKg, ct).ConfigureAwait(false); }
                catch (MonitorErpException ex) { Warn(result, $"artikli {part.ArticleNumber} kaal jäi kirjutamata: {ex.Message}"); }

                try
                {
                    if (await client.FindPlanningInformationIdAsync(partId, ct).ConfigureAwait(false) is { } planningId)
                        await client.UpdatePlanningInformationAsync(planningId, part.Quantity, settings.LotSizingRule, ct).ConfigureAwait(false);
                    else
                        Warn(result, $"artiklil {part.ArticleNumber} ei leitud lao 1 planeerimisinfot – partii suurus jäi kirjutamata.");
                }
                catch (MonitorErpException ex) { Warn(result, $"artikli {part.ArticleNumber} planeerimisinfo jäi kirjutamata: {ex.Message}"); }

                foreach (var op in part.Operations)
                {
                    step = $"Artikli {part.ArticleNumber} operatsioon {op.Number} {op.WorkCenter}";
                    long rowId = await client.AddOperationRowAsync(partId, check.WorkCenterIds[op.WorkCenter], op.Number, ct).ConfigureAwait(false);
                    await client.UpdateOperationRowAsync(rowId, op.SetupMin, op.UnitMin, ct).ConfigureAwait(false);
                }

                step = $"Artikli {part.ArticleNumber} materjalirida";
                await client.AddMaterialRowAsync(partId, check.MaterialPartIds[part.Material], part.Operations[0].Number, part.MaterialQuantityKg, ct).ConfigureAwait(false);

                step = $"Artikli {part.ArticleNumber} pakkumise rida";
                await client.AddQuoteRowAsync(result.QuoteId, partId, part.Quantity, ct).ConfigureAwait(false);

                if (part.DrawingFiles.Count > 0 && check.FilePathId is { } filePathId)
                {
                    try
                    {
                        long revisionId = await client.AddRevisionAsync(partId, settings.Revision, ct).ConfigureAwait(false);
                        long commentId = await client.CreateRevisionCommentAsync(revisionId, ct).ConfigureAwait(false);
                        int linked = 0;
                        foreach (string file in part.DrawingFiles)
                        {
                            try { await client.AddFileToCommentAsync(commentId, file, filePathId, ct).ConfigureAwait(false); linked++; }
                            catch (MonitorErpException ex) { Warn(result, $"artikli {part.ArticleNumber} joonis {file} jäi linkimata: {ex.Message}"); }
                        }
                        result.Log.Add($"Artiklile {part.ArticleNumber} lingitud {linked} joonist.");
                    }
                    catch (MonitorErpException ex) { Warn(result, $"artikli {part.ArticleNumber} joonised jäid linkimata: {ex.Message}"); }
                }
            }

            step = "Pakkumise numbri lugemine";
            progress?.Report("Loen pakkumise numbri…");
            try { result.QuoteNumber = await client.GetQuoteNumberAsync(result.QuoteId, ct).ConfigureAwait(false); }
            catch (MonitorErpException ex) { Warn(result, "pakkumise numbrit ei õnnestunud lugeda: " + ex.Message); }
            result.Log.Add($"Valmis: {plan.Parts.Count} artiklit, pakkumine {result.QuoteNumber ?? "id " + result.QuoteId}." + (result.Warnings > 0 ? $" Hoiatusi: {result.Warnings} – vaata üle." : ""));
        }
        catch (Exception ex)
        {
            // Iga viga (ka ootamatu) peab jätma alles teadmise, mis on Monitoris juba loodud.
            result.Failure = $"{step} ebaõnnestus: {ex.Message}";
            result.Log.Add("KATKES: " + result.Failure);
            // Kui Monitor ise vastas veaga, kirjet ei loodud. Kui vastust ei tulnud (võrk, ajapiir), võib loomise käsk olla siiski täidetud.
            bool answered = ex is MonitorErpException { StatusCode: not null };
            if (!answered && (step == "Pakkumise loomine" || step.EndsWith(" loomine", StringComparison.Ordinal)))
            {
                result.Uncertain = true;
                result.Log.Add($"TÄHELEPANU: Monitor ei vastanud sammule „{step}” – see kirje VÕIB Monitoris siiski olemas olla. Kontrolli Monitorist.");
            }
            result.Log.Add(result.QuoteId > 0
                ? $"Monitoris on juba: pakkumine id {result.QuoteId}" + (result.CreatedArticles.Count > 0 ? $" ja artiklid {string.Join(", ", result.CreatedArticles)}" : "")
                  + ". Viimane artikkel võib olla poolik – vaata see Monitoris üle. Uuel saatmisel luuakse uued numbrid."
                : result.Uncertain ? "Ei ole teada, kas pakkumine Monitori loodi – kontrolli Monitorist." : "Monitori ei loodud midagi.");
        }
        return result;
    }

    private static void Warn(PistikResult result, string text)
    {
        result.Warnings++;
        result.Log.Add("HOIATUS: " + text);
    }
}
