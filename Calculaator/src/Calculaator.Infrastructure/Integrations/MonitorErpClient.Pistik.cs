using System.Globalization;
using System.Text.Json;

namespace FinestSteelCalculator.Infrastructure.Integrations;

public sealed record MonitorWorkCenter(long Id, string Number);

public sealed record MonitorFilePath(long Id, string Description);

/// <summary>
/// 2.7.36 Pistik: Monitori API kutsed, mida endine pistik (monitor_api.py) kasutas – samad teed ja samad kehad. Monitor annab id-d
/// vastustes sõnedena ja endine pistik saatis need sõnedena tagasi (samuti operatsiooninumbri, <c>EntityType</c> „2” ja
/// <c>EntityCommentType</c> „0”); kogused, kaalud ja ajad on arvud. Kehad on jäetud täpselt selliseks, nagu need Monitoris töötanud on.
/// </summary>
public sealed partial class MonitorErpClient
{
    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private async Task<long> PostForIdAsync(string path, object body, string what, CancellationToken ct)
    {
        string json = await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, path), body, what, ct).ConfigureAwait(false);
        return MonitorErpJson.EntityId(json, preferRoot: false)
            ?? throw new MonitorErpException($"{what}: Monitor ei tagastanud loodud kirje id-d.");
    }

    /// <summary>Töökeskus numbri (koodi) järgi: GET Manufacturing/WorkCenters?$filter=Number eq '…'. null = puudub.</summary>
    public async Task<MonitorWorkCenter?> FindWorkCenterAsync(string number, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$filter", "Number eq " + MonitorErpUrls.ODataString(number.Trim())));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Manufacturing/WorkCenters?" + query), null, $"Töökeskuse {number} otsing", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json).Select(e => new MonitorWorkCenter(MonitorErpJson.Long(e, "Id") ?? 0, MonitorErpJson.Str(e, "Number")))
            .FirstOrDefault(w => w.Id != 0);
    }

    /// <summary>Artiklid täpse kirjelduse järgi: GET Inventory/Parts?$filter=Description eq '…' (materjali artikkel; olemasoleva detaili kontroll).</summary>
    public async Task<IReadOnlyList<MonitorPart>> FindPartsByDescriptionAsync(string description, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$filter", "Description eq " + MonitorErpUrls.ODataString(description.Trim())),
            ("$select", "Id,PartNumber,Description"), ("$top", "5"));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Inventory/Parts?" + query), null, $"Artikli „{description}” otsing", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json)
            .Select(e => new MonitorPart(MonitorErpJson.Long(e, "Id") ?? 0, MonitorErpJson.Str(e, "PartNumber"), MonitorErpJson.Str(e, "Description")))
            .Where(p => p.Id != 0).ToList();
    }

    /// <summary>Kliendid täpse nime järgi: GET Sales/Customers?$filter=Name eq '…'.</summary>
    public async Task<IReadOnlyList<MonitorCustomer>> FindCustomersByNameAsync(string name, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$filter", "Name eq " + MonitorErpUrls.ODataString(name.Trim())), ("$select", "Id,Code,Name"), ("$top", "5"));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Sales/Customers?" + query), null, "Kliendi otsing", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json).Select(e => new MonitorCustomer(MonitorErpJson.Long(e, "Id") ?? 0, MonitorErpJson.Str(e, "Code"), MonitorErpJson.Str(e, "Name")))
            .Where(c => c.Id != 0).ToList();
    }

    /// <summary>Ühik koodi järgi: GET Common/Units?$filter=Code eq '…'.</summary>
    public async Task<MonitorUnit?> FindUnitAsync(string code, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$filter", "Code eq " + MonitorErpUrls.ODataString(code.Trim())));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Common/Units?" + query), null, $"Ühiku {code} otsing", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json).Select(e => new MonitorUnit(MonitorErpJson.Long(e, "Id") ?? 0, MonitorErpJson.Str(e, "Code"), MonitorErpJson.Str(e, "Description")))
            .FirstOrDefault(u => u.Id != 0);
    }

    /// <summary>Failitee kirjelduse järgi: GET Common/FilePaths?$filter=Description eq '…'.</summary>
    public async Task<MonitorFilePath?> FindFilePathAsync(string description, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$filter", "Description eq " + MonitorErpUrls.ODataString(description.Trim())));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Common/FilePaths?" + query), null, $"Failitee „{description}” otsing", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json).Select(e => new MonitorFilePath(MonitorErpJson.Long(e, "Id") ?? 0, MonitorErpJson.Str(e, "Description")))
            .FirstOrDefault(f => f.Id != 0);
    }

    /// <summary>POST Manufacturing/Preparations/Create – uus valmistatav artikkel koos ettevalmistusega; tagastab artikli id.</summary>
    public Task<long> CreatePreparationAsync(string partNumber, string partDescription, long unitId, CancellationToken ct = default)
        => PostForIdAsync("Manufacturing/Preparations/Create", new Dictionary<string, object?>
        {
            ["PartNumber"] = partNumber, ["PartDescription"] = partDescription, ["PartType"] = MonitorPartTypes.Manufactured, ["UnitId"] = Id(unitId),
        }, $"Artikli {partNumber} loomine", ct);

    /// <summary>POST Manufacturing/Preparations/AddOperationRow; tagastab operatsioonirea id.</summary>
    public Task<long> AddOperationRowAsync(long ownerPartId, long workCenterId, int operationNumber, CancellationToken ct = default)
        => PostForIdAsync("Manufacturing/Preparations/AddOperationRow", new Dictionary<string, object?>
        {
            ["OwnerPartId"] = Id(ownerPartId), ["WorkcenterId"] = Id(workCenterId), ["OperationNumber"] = operationNumber.ToString(CultureInfo.InvariantCulture),
        }, $"Operatsiooni {operationNumber} lisamine", ct);

    /// <summary>POST Manufacturing/OperationRows/Update – seadistusaeg ja tükiaeg minutites (Monitorile 100 ns ühikutes).</summary>
    public async Task UpdateOperationRowAsync(long operationRowId, double setupMin, double unitMin, CancellationToken ct = default)
        => await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Manufacturing/OperationRows/Update"), new Dictionary<string, object?>
        {
            ["OperationRowId"] = Id(operationRowId),
            ["TimeCode"] = new Dictionary<string, object> { ["Value"] = 0 },
            ["TimeUnit"] = new Dictionary<string, object> { ["Value"] = 1 },
            ["SetupTime"] = new Dictionary<string, object> { ["Value"] = PistikCalculator.MonitorTicks(setupMin) },
            ["UnitTime"] = new Dictionary<string, object> { ["Value"] = PistikCalculator.MonitorTicks(unitMin) },
        }, "Operatsiooni aegade kirjutamine", ct).ConfigureAwait(false);

    /// <summary>POST Manufacturing/Preparations/AddMaterialRow – materjalirida olemasoleva artikliga.</summary>
    public async Task AddMaterialRowAsync(long ownerPartId, long materialPartId, int toOperation, double quantity, CancellationToken ct = default)
        => await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Manufacturing/Preparations/AddMaterialRow"), new Dictionary<string, object?>
        {
            ["OwnerPartId"] = Id(ownerPartId), ["PartId"] = Id(materialPartId), ["ToOperation"] = toOperation.ToString(CultureInfo.InvariantCulture), ["Quantity"] = quantity,
        }, "Materjalirea lisamine", ct).ConfigureAwait(false);

    /// <summary>POST Sales/Quotes/Create ainult kliendiga (read lisatakse eraldi); tagastab pakkumise id.</summary>
    public async Task<long> CreateEmptyQuoteAsync(long customerId, CancellationToken ct = default)
    {
        string json = await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Sales/Quotes/Create"),
            new Dictionary<string, object?> { ["CustomerId"] = Id(customerId) }, "Pakkumise loomine", ct).ConfigureAwait(false);
        return MonitorErpJson.EntityId(json, preferRoot: true) ?? throw new MonitorErpException("Pakkumise loomine: Monitor ei tagastanud pakkumise id-d.");
    }

    /// <summary>POST Sales/Quotes/AddRow.</summary>
    public async Task AddQuoteRowAsync(long quoteId, long partId, double orderedQuantity, CancellationToken ct = default)
        => await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Sales/Quotes/AddRow"), new Dictionary<string, object?>
        {
            ["QuoteId"] = Id(quoteId), ["PartId"] = Id(partId), ["OrderedQuantity"] = orderedQuantity,
        }, "Pakkumise rea lisamine", ct).ConfigureAwait(false);

    /// <summary>POST Inventory/Parts/SetProperties – artikli kaal.</summary>
    public async Task SetPartWeightAsync(long partId, double weightPerUnit, CancellationToken ct = default)
        => await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Inventory/Parts/SetProperties"), new Dictionary<string, object?>
        {
            ["PartId"] = Id(partId), ["WeightPerUnit"] = new Dictionary<string, object> { ["Value"] = weightPerUnit },
        }, "Artikli kaalu kirjutamine", ct).ConfigureAwait(false);

    /// <summary>Artikli planeerimisinfo id laos 1: GET Inventory/Parts?$select=Id&amp;$expand=PartPlanningInformations&amp;$filter=Id eq '…'. null = puudub.</summary>
    public async Task<long?> FindPlanningInformationIdAsync(long partId, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$select", "Id"), ("$expand", "PartPlanningInformations"), ("$filter", "Id eq " + MonitorErpUrls.ODataString(Id(partId))));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Inventory/Parts?" + query), null, "Planeerimisinfo lugemine", ct).ConfigureAwait(false);
        var part = MonitorErpJson.Items(json).FirstOrDefault();
        if (part.ValueKind != JsonValueKind.Object || MonitorErpJson.Get(part, "PartPlanningInformations") is not { } infos) return null;
        foreach (var info in MonitorErpJson.Items(infos))
            if (MonitorErpJson.Long(info, "WarehouseId") == 1 && MonitorErpJson.Long(info, "Id") is { } id and > 0) return id;
        return null;
    }

    /// <summary>POST Inventory/Parts/UpdatePartPlanningInformation – partii suurus (Eoq) ja partii reegel.</summary>
    public async Task UpdatePlanningInformationAsync(long planningInformationId, double eoq, int lotSizingRule, CancellationToken ct = default)
        => await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Inventory/Parts/UpdatePartPlanningInformation"), new Dictionary<string, object?>
        {
            ["PartPlanningInformationId"] = Id(planningInformationId),
            ["Eoq"] = new Dictionary<string, object> { ["Value"] = eoq },
            ["LotSizingRule"] = new Dictionary<string, object> { ["Value"] = lotSizingRule },
        }, "Planeerimisinfo kirjutamine", ct).ConfigureAwait(false);

    /// <summary>POST Inventory/Parts/AddRevision; tagastab revisjoni id.</summary>
    public Task<long> AddRevisionAsync(long partId, string number, CancellationToken ct = default)
        => PostForIdAsync("Inventory/Parts/AddRevision", new Dictionary<string, object?> { ["PartId"] = Id(partId), ["Number"] = number }, "Revisjoni lisamine", ct);

    /// <summary>POST Common/Commands/CreateComment revisjonile (EntityType „2”, EntityCommentType „0”); tagastab kommentaari id.</summary>
    public Task<long> CreateRevisionCommentAsync(long revisionId, CancellationToken ct = default)
        => PostForIdAsync("Common/Commands/CreateComment", new Dictionary<string, object?>
        {
            ["EntityId"] = Id(revisionId), ["EntityType"] = "2", ["EntityCommentType"] = "0",
        }, "Kommentaari loomine", ct);

    /// <summary>POST Common/Commands/AddFileToComment – lingib faili kommentaarile.</summary>
    public async Task AddFileToCommentAsync(long commentId, string fileName, long filePathId, CancellationToken ct = default)
        => await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Common/Commands/AddFileToComment"), new Dictionary<string, object?>
        {
            ["CommentId"] = Id(commentId), ["FileName"] = fileName, ["FilePathId"] = Id(filePathId), ["IsDefault"] = true, ["AutomaticPrintOut"] = false,
        }, "Joonise linkimine", ct).ConfigureAwait(false);
}
