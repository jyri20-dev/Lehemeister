using System.Text.Json.Serialization;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.Core.Models;

public enum DrawingObjectRole { Automatic, Cut, Engrave, Exclude }
public enum SourceColorMode { Unknown, ByLayer, ByBlock, Aci, TrueColor }

/// <summary>Unchanged source objects in one world coordinate frame. Selection never changes this snapshot.</summary>
public sealed record SourceDrawing
{
    public string SourcePath { get; init; } = "";
    public string ContentHash { get; init; } = "";
    public int InsUnits { get; init; }
    public IReadOnlyList<SourceObject> Objects { get; init; } = Array.Empty<SourceObject>();
    public IReadOnlyList<ImportDiagnostic> Diagnostics { get; init; } = Array.Empty<ImportDiagnostic>();
    [JsonIgnore] public DrawingHints? Hints { get; init; }
    public bool IsConverted { get; init; }
}

public readonly record struct SourceTransform(double A, double B, double C, double D, double Tx, double Ty);

/// <summary>One source entity instance, including block provenance and unfiltered open geometry.</summary>
public sealed record SourceObject
{
    public string Id { get; init; } = "";
    public string Handle { get; init; } = "";
    public IReadOnlyList<string> SourceObjectIds { get; init; } = Array.Empty<string>();
    public string BlockPath { get; init; } = "";
    public SourceTransform Transform { get; init; } = new(1, 0, 0, 1, 0, 0);
    public string SourceLayer { get; init; } = "0";
    public string Layer { get; init; } = "0";
    public SourceColorMode ColorMode { get; init; }
    public int? Aci { get; init; }
    public int? Rgb { get; init; }
    public int? EffectiveRgb { get; init; }
    public string Linetype { get; init; } = "CONTINUOUS";
    public string Kind { get; init; } = "";
    public bool IsVisible { get; init; } = true;
    public bool GeometrySupported { get; init; }
    public bool Closed { get; init; }
    public IReadOnlyList<Point2D> Points { get; init; } = Array.Empty<Point2D>();
    public string ReferenceText { get; init; } = "";
    public DrawingObjectRole DefaultRole { get; init; } = DrawingObjectRole.Exclude;
    public DrawingObjectRole SuggestedRole { get; init; } = DrawingObjectRole.Automatic;
}
