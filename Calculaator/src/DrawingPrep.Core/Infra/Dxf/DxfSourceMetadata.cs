using System.Runtime.CompilerServices;
using netDxf.Entities;
using netDxf.Tables;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>Reader-only metadata that netDxf's legacy entity objects cannot represent.</summary>
internal sealed record DxfSourceMetadata(string Handle, string Layer, string Linetype, string Kind,
    string Text, IReadOnlyList<(double X,double Y)> Anchors, bool IsReference);

internal static class DxfSourceMetadataStore
{
    private static readonly ConditionalWeakTable<EntityObject,DxfSourceMetadata> Items = new();
    private static readonly ConditionalWeakTable<Layer,LayerSourceInfo> Layers = new();
    private sealed record LayerSourceInfo(string Name,string Linetype);
    public static void SetLayer(Layer layer,string name,string line) { Layers.Remove(layer);Layers.Add(layer,new(name,line)); }
    public static string LayerName(Layer? layer) => layer == null ? "0" : Layers.TryGetValue(layer,out var info) ? info.Name : layer.Name;
    public static string LayerLinetype(Layer? layer) => layer == null ? "UNKNOWN" : Layers.TryGetValue(layer,out var info) ? info.Linetype : layer.Linetype?.Name ?? "UNKNOWN";
    public static void Set(EntityObject entity,DxfSourceMetadata metadata) { Items.Remove(entity);Items.Add(entity,metadata); }
    public static DxfSourceMetadata? Get(EntityObject entity) => Items.TryGetValue(entity,out var value)?value:null;
}
