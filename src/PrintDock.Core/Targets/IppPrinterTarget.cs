namespace PrintDock.Core.Targets;

/// <summary>
/// Validated IPP/IPPS printer target. IPP and SMB are protocols, not
/// operating systems. User-info credentials in the URI are rejected outright:
/// PrintDock never persists supplied credentials.
/// </summary>
public sealed record IppPrinterTarget(
    bool UseTls,
    ServerTarget Server,
    int Port,
    string Path)
{
    public string Scheme => UseTls ? "ipps" : "ipp";

    public Uri ToHttpUri()
    {
        string host = Server.Kind == ServerTargetKind.IPv6 ? $"[{Server.Host}]" : Server.Host;
        return new Uri($"{(UseTls ? "https" : "http")}://{host}:{Port}{Path}");
    }

    public string ToIppUri()
    {
        string host = Server.Kind == ServerTargetKind.IPv6 ? $"[{Server.Host}]" : Server.Host;
        return $"{Scheme}://{host}:{Port}{Path}";
    }

    public static bool TryParse(string? input, out IppPrinterTarget? target, out string error)
    {
        target = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "IPP URI is empty.";
            return false;
        }

        string value = input.Trim();
        if (value.Any(char.IsControl) || value.Any(c => c is ';' or '|' or '`' or '$' or '<' or '>' or '"' or '\''))
        {
            error = "IPP URI contains characters that are not allowed.";
            return false;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != "ipp" && uri.Scheme != "ipps"))
        {
            error = "IPP URI must start with ipp:// or ipps://.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "IPP URI must not embed credentials.";
            return false;
        }

        if (!ServerTarget.TryParse(uri.Host, out ServerTarget? server, out error))
        {
            return false;
        }

        int port = uri.IsDefaultPort || uri.Port <= 0 ? 631 : uri.Port;
        string path = string.IsNullOrWhiteSpace(uri.AbsolutePath) ? "/ipp/print" : uri.AbsolutePath;
        target = new IppPrinterTarget(uri.Scheme == "ipps", server!, port, path);
        return true;
    }
}
