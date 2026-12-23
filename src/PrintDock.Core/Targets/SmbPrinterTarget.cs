namespace PrintDock.Core.Targets;

/// <summary>
/// A validated SMB printer target. The UNC path is built only from typed,
/// validated components; user input is never concatenated into a path or a
/// shell command.
/// </summary>
public sealed record SmbPrinterTarget(ServerTarget Server, PrinterShareName Share)
{
    public string ToUncPath()
    {
        // UNC cannot carry a raw IPv6 literal; Windows uses the
        // ipv6-literal.net form (colons and zone separator become dashes).
        string host = Server.Kind == ServerTargetKind.IPv6
            ? Server.Host.Replace(':', '-').Replace('%', 's') + ".ipv6-literal.net"
            : Server.Host;
        return $@"\\{host}\{Share.Value}";
    }

    /// <summary>Parses a pasted UNC path such as <c>\\print-server\HP LaserJet</c>.</summary>
    public static bool TryParseUnc(string? input, out SmbPrinterTarget? target, out string error)
    {
        target = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "UNC path is empty.";
            return false;
        }

        string value = input.Trim();
        if (!value.StartsWith(@"\\", StringComparison.Ordinal))
        {
            error = "UNC path must start with \\\\.";
            return false;
        }

        string[] segments = value[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length != 2)
        {
            error = "UNC path must be \\\\server\\share with no extra path segments.";
            return false;
        }

        if (!ServerTarget.TryParse(segments[0], out ServerTarget? server, out error))
        {
            return false;
        }

        if (!PrinterShareName.TryParse(segments[1], out PrinterShareName? share, out error))
        {
            return false;
        }

        target = new SmbPrinterTarget(server!, share!);
        return true;
    }
}
