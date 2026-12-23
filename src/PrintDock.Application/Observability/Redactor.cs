using System.Text.RegularExpressions;

namespace PrintDock.Application.Observability;

/// <summary>
/// Redaction boundary for logs and support reports: credential material must
/// never reach a log line or an exported file. Applied when events are
/// created and again when a report is exported (defense in depth).
/// </summary>
public static partial class Redactor
{
    public const string Mask = "***";

    private static readonly string[] SensitiveKeyFragments =
    {
        "password", "passwd", "token", "secret", "credential", "authorization", "api-key", "apikey",
    };

    public static bool IsSensitiveKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return SensitiveKeyFragments.Any(
            fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    public static string RedactValue(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return IsSensitiveKey(key) ? Mask : RedactText(value);
    }

    public static IReadOnlyDictionary<string, string> RedactParameters(
        IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        Dictionary<string, string> redacted = new(StringComparer.Ordinal);
        foreach ((string key, string value) in parameters)
        {
            redacted[key] = RedactValue(key, value);
        }

        return redacted;
    }

    public static string RedactText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string result = UriUserInfoPattern().Replace(text, "$1" + Mask + "@");
        result = BearerPattern().Replace(result, "Bearer " + Mask);
        result = KeyValueSecretPattern().Replace(result, "$1" + Mask);
        return result;
    }

    [GeneratedRegex(@"(://)[^/@\s]+@")]
    private static partial Regex UriUserInfoPattern();

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._\-]+", RegexOptions.IgnoreCase)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(@"((?:password|passwd|token|secret|credential|authorization|api[-_]?key)\s*[:=]\s*)(?!(?:\*\*\*|Bearer\b))\S+", RegexOptions.IgnoreCase)]
    private static partial Regex KeyValueSecretPattern();
}
