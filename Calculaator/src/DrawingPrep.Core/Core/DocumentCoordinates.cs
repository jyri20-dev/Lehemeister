using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Core.Models;

/// <summary>Source coordinates use double precision, and Y increases downwards.</summary>
public static class DocumentCoordinates
{
    public const bool SourceYAxisPointsDown = true;
}

public enum DocumentSourceUnit { PdfPoint, ImagePixel }

public readonly record struct DocumentRect(double X0, double Y0, double X1, double Y1)
{
    [JsonIgnore] public double Width => X1 - X0;
    [JsonIgnore] public double Height => Y1 - Y0;
}

/// <summary>x'=A*x+C*y+E; y'=B*x+D*y+F. Then(next) applies next after this.</summary>
[JsonConverter(typeof(DocumentAffineConverter))]
public readonly record struct Affine2D
{
    public double A { get; }
    public double B { get; }
    public double C { get; }
    public double D { get; }
    public double E { get; }
    public double F { get; }
    public static Affine2D Identity => new(1, 0, 0, 1, 0, 0);

    public Affine2D(double a, double b, double c, double d, double e, double f)
    {
        A = a; B = b; C = c; D = d; E = e; F = f;
        Validate();
    }

    private void Validate()
    {
        if (!double.IsFinite(A) || !double.IsFinite(B) || !double.IsFinite(C) || !double.IsFinite(D) || !double.IsFinite(E) || !double.IsFinite(F))
            throw new ArgumentException("Affine coefficients must be finite.");
        double m = Math.Max(Math.Max(Math.Abs(A), Math.Abs(B)), Math.Max(Math.Abs(C), Math.Abs(D)));
        // Normalize before multiplying: uniform microscopic/huge matrices remain valid.
        double det = m == 0 ? 0 : (A / m) * (D / m) - (B / m) * (C / m);
        if (Math.Abs(det) <= DocumentScalePolicy.V1.MatrixSingularityThreshold)
            throw new ArgumentException("Affine matrix is singular or ill-conditioned.");
    }

    public Point2D Map(Point2D point)
    {
        Validate();
        ArgumentNullException.ThrowIfNull(point);
        double x = A * point.X + C * point.Y + E, y = B * point.X + D * point.Y + F;
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new ArgumentException("Mapped coordinates must be finite.", nameof(point));
        return new(x, y);
    }

    public Affine2D Then(Affine2D next)
    {
        Validate(); next.Validate();
        return new(next.A * A + next.C * B, next.B * A + next.D * B,
            next.A * C + next.C * D, next.B * C + next.D * D,
            next.A * E + next.C * F + next.E, next.B * E + next.D * F + next.F);
    }

    public Affine2D Inverse()
    {
        Validate();
        double m = Math.Max(Math.Max(Math.Abs(A), Math.Abs(B)), Math.Max(Math.Abs(C), Math.Abs(D)));
        double det = (A / m) * (D / m) - (B / m) * (C / m);
        double a = ((D / m) / det) / m, b = -((B / m) / det) / m;
        double c = -((C / m) / det) / m, d = ((A / m) / det) / m;
        return new(a, b, c, d, -(a * E + c * F), -(b * E + d * F));
    }
}

public sealed class DocumentAffineConverter : JsonConverter<Affine2D>
{
    public override Affine2D Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Affine matrix must be a six-number array.");
        Span<double> values = stackalloc double[6];
        for (int i = 0; i < values.Length; i++)
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetDouble(out values[i])) throw new JsonException("Affine matrix must be a six-number array.");
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw new JsonException("Affine matrix must contain exactly six numbers.");
        try { return new(values[0], values[1], values[2], values[3], values[4], values[5]); }
        catch (ArgumentException ex) { throw new JsonException("Invalid affine matrix.", ex); }
    }

    public override void Write(Utf8JsonWriter writer, Affine2D value, JsonSerializerOptions options)
    {
        // Default(struct) must not silently put a singular matrix on the wire.
        _ = value.Map(new Point2D(0, 0));
        writer.WriteStartArray();
        writer.WriteNumberValue(value.A); writer.WriteNumberValue(value.B); writer.WriteNumberValue(value.C);
        writer.WriteNumberValue(value.D); writer.WriteNumberValue(value.E); writer.WriteNumberValue(value.F);
        writer.WriteEndArray();
    }
}

/// <summary>The shared Python/.NET wire contract. Null values are intentionally preserved.</summary>
public static class DocumentJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();
    public static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
