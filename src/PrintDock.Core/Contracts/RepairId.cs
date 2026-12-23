using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PrintDock.Core.Contracts;

/// <summary>
/// Stable, machine-readable repair identifier such as
/// <c>NET.TCP_445</c> or <c>PRINT.SERVICE_STATUS</c>. IDs are OS-neutral where
/// semantics match; OS-specific IDs are prefixed, for example
/// <c>WIN.PRINT.RPC_POLICY</c> or <c>LINUX.CUPS.SCHEDULER</c>.
/// </summary>
[JsonConverter(typeof(RepairIdJsonConverter))]
public readonly partial record struct RepairId
{
    public RepairId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        string trimmed = value.Trim();
        if (!StableIdPattern().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"Invalid repair ID '{value}'. Expected segments of uppercase letters, digits and underscores separated by dots, for example NET.TCP_445.",
                nameof(value));
        }

        Value = trimmed;
    }

    public string Value { get; }

    public override string ToString() => Value;

    [GeneratedRegex("^[A-Z][A-Z0-9_]*(\\.[A-Z][A-Z0-9_]*)+$")]
    private static partial Regex StableIdPattern();
}

internal sealed class RepairIdJsonConverter : JsonConverter<RepairId>
{
    public override RepairId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return new RepairId(reader.GetString() ?? throw new JsonException("Repair ID must be a string."));
    }

    public override void Write(Utf8JsonWriter writer, RepairId value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.Value);
    }
}
