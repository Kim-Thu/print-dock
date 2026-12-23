using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrintDock.Core.Contracts;

/// <summary>
/// Canonical JSON settings for PrintDock contracts: camelCase properties and
/// enums as strings, so exported reports stay readable and stable.
/// </summary>
public static class PrintDockJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
