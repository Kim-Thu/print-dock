using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PrintDock.Core.Contracts;

/// <summary>
/// Stable, machine-readable diagnostic identifier such as
/// <c>NET.TCP_445</c> or <c>PRINT.SERVICE_STATUS</c>. IDs are OS-neutral where
/// semantics match; OS-specific IDs are prefixed, for example
/// <c>WIN.PRINT.RPC_POLICY</c> or <c>LINUX.CUPS.SCHEDULER</c>.
/// </summary>
[JsonConverter(typeof(DiagnosticIdJsonConverter))]
public readonly partial record struct DiagnosticId
{
    public DiagnosticId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        string trimmed = value.Trim();
        if (!StableIdPattern().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"Invalid diagnostic ID '{value}'. Expected segments of uppercase letters, digits and underscores separated by dots, for example NET.TCP_445.",
                nameof(value));
        }

        Value = trimmed;
    }

    public string Value { get; }

    public override string ToString() => Value;

    [GeneratedRegex("^[A-Z][A-Z0-9_]*(\\.[A-Z][A-Z0-9_]*)+$")]
    private static partial Regex StableIdPattern();
}

internal sealed class DiagnosticIdJsonConverter : JsonConverter<DiagnosticId>
{
    public override DiagnosticId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return new DiagnosticId(reader.GetString() ?? throw new JsonException("Diagnostic ID must be a string."));
    }

    public override void Write(Utf8JsonWriter writer, DiagnosticId value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.Value);
    }
}
