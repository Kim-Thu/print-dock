namespace PrintDock.Core.Targets;

/// <summary>
/// A validated printer share name (the SMB share, not the display name).
/// Spaces and Unicode are allowed; path separators, control characters and
/// shell metacharacters are not, so a share name can never break out of the
/// UNC path or a command argument.
/// </summary>
public sealed record PrinterShareName
{
    private PrinterShareName(string value) => Value = value;

    public string Value { get; }

    public static bool TryParse(string? input, out PrinterShareName? share, out string error)
    {
        share = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Printer share name is empty.";
            return false;
        }

        string value = input.Trim().TrimEnd('\\', '/').Trim();
        if (value.Length == 0 || value.Length > 80)
        {
            error = "Printer share name must be 1-80 characters.";
            return false;
        }

        if (value is "." or ".." || value.Any(char.IsControl) || value.Any(IsForbiddenCharacter))
        {
            error = "Printer share name contains characters that are not allowed in a share name.";
            return false;
        }

        share = new PrinterShareName(value);
        return true;
    }

    public static PrinterShareName Parse(string input) =>
        TryParse(input, out PrinterShareName? share, out string error)
            ? share!
            : throw new ArgumentException(error, nameof(input));

    public override string ToString() => Value;

    private static bool IsForbiddenCharacter(char c) =>
        c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or
        ';' or '&' or '`' or '$' or '^' or '%' or '\'' or '(' or ')' or '{' or '}';
}

/// <summary>
/// Human-facing printer display name. Deliberately a different type from
/// <see cref="PrinterShareName"/> so a display name cannot be passed where a
/// share name is required.
/// </summary>
public sealed record PrinterDisplayName
{
    private PrinterDisplayName(string value) => Value = value;

    public string Value { get; }

    public static bool TryParse(string? input, out PrinterDisplayName? name, out string error)
    {
        name = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Printer display name is empty.";
            return false;
        }

        string value = input.Trim();
        if (value.Length > 220 || value.Any(char.IsControl))
        {
            error = "Printer display name is not valid.";
            return false;
        }

        name = new PrinterDisplayName(value);
        return true;
    }

    public override string ToString() => Value;
}
