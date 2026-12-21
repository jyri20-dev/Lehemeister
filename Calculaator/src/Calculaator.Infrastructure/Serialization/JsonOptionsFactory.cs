using System.Text.Json;
using System.Text.Json.Serialization;
namespace FinestSteelCalculator.Infrastructure.Serialization;
public static class JsonOptionsFactory
{
    public static JsonSerializerOptions CreateIndented() => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}