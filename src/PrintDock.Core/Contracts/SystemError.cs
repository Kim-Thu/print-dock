using System.Globalization;
using System.Text.Json.Serialization;

namespace PrintDock.Core.Contracts;

/// <summary>
/// Normalized OS/protocol error. Machine decisions use <see cref="Source"/>,
/// <see cref="NativeCode"/> and <see cref="SymbolicName"/>; localized OS text
/// is never a decision input. <see cref="SafeMessage"/> is safe to show and log.
/// </summary>
public sealed record SystemError
{
    public SystemError(
        string source,
        string operation,
        long? nativeCode,
        string? symbolicName,
        string safeMessage)
    {
        Source = Guard.NotNullOrWhiteSpace(source, nameof(source));
        Operation = Guard.NotNullOrWhiteSpace(operation, nameof(operation));
        NativeCode = nativeCode;
        SymbolicName = string.IsNullOrWhiteSpace(symbolicName) ? null : symbolicName.Trim();
        SafeMessage = Guard.NotNullOrWhiteSpace(safeMessage, nameof(safeMessage));
    }

    public string Source { get; }

    public string Operation { get; }

    public long? NativeCode { get; }

    public string? SymbolicName { get; }

    public string SafeMessage { get; }

    /// <summary>Native code in hex (for example 0x0000011B), when known.</summary>
    [JsonIgnore]
    public string? NativeCodeHex => NativeCode is null
        ? null
        : "0x" + NativeCode.Value.ToString("X8", CultureInfo.InvariantCulture);
}
