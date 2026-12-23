using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace PrintDock.Core.Targets;

public enum ServerTargetKind
{
    Hostname,
    IPv4,
    IPv6,
}

/// <summary>
/// A validated, normalized server target (hostname or IP literal). Instances
/// can only be created through <see cref="TryParse"/>, so anything reaching an
/// OS adapter has already passed validation: no whitespace/control characters,
/// no shell metacharacters, no path separators. Input is data, never command text.
/// </summary>
public sealed record ServerTarget
{
    private ServerTarget(string host, ServerTargetKind kind, IPAddress? address)
    {
        Host = host;
        Kind = kind;
        Address = address;
    }

    /// <summary>Normalized host: lower-case hostname, canonical IP literal.</summary>
    public string Host { get; }

    public ServerTargetKind Kind { get; }

    public IPAddress? Address { get; }

    public static bool TryParse(string? input, out ServerTarget? target, out string error)
    {
        target = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Server is empty.";
            return false;
        }

        string value = input.Trim();
        if (value.Length > 253)
        {
            error = "Server name is too long.";
            return false;
        }

        // IPv6 literal, optionally bracketed as pasted from a URI.
        string unbracketed = value.StartsWith('[') && value.EndsWith(']')
            ? value[1..^1]
            : value;

        if (unbracketed.Any(char.IsControl) || unbracketed.Any(IsForbiddenCharacter))
        {
            error = "Server contains characters that are not allowed in a hostname or IP address.";
            return false;
        }

        if (unbracketed.Contains(':'))
        {
            if (IPAddress.TryParse(unbracketed, out IPAddress? ipv6) &&
                ipv6.AddressFamily == AddressFamily.InterNetworkV6)
            {
                target = new ServerTarget(ipv6.ToString(), ServerTargetKind.IPv6, ipv6);
                return true;
            }

            error = "IPv6 address is not valid.";
            return false;
        }

        // Anything that looks like an IPv4 attempt must be a strict dotted quad;
        // shorthand forms (192.168.1) and leading-zero octets are ambiguous.
        if (unbracketed.All(c => char.IsAsciiDigit(c) || c == '.'))
        {
            string[] parts = unbracketed.Split('.');
            bool strict = parts.Length == 4 && parts.All(part =>
                part.Length is >= 1 and <= 3 &&
                (part.Length == 1 || part[0] != '0') &&
                byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _));
            if (strict && IPAddress.TryParse(unbracketed, out IPAddress? ipv4))
            {
                target = new ServerTarget(ipv4.ToString(), ServerTargetKind.IPv4, ipv4);
                return true;
            }

            error = "IPv4 address is not valid.";
            return false;
        }

        string hostname = unbracketed.TrimEnd('.');
        if (hostname.Length == 0 || hostname.Contains("..", StringComparison.Ordinal))
        {
            error = "Hostname is not valid.";
            return false;
        }

        string ascii;
        try
        {
            ascii = new IdnMapping().GetAscii(hostname);
        }
        catch (ArgumentException)
        {
            error = "Hostname is not valid.";
            return false;
        }

        foreach (string label in ascii.Split('.'))
        {
            bool labelValid = label.Length is >= 1 and <= 63 &&
                !label.StartsWith('-') && !label.EndsWith('-') &&
                label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
            if (!labelValid)
            {
                error = "Hostname is not valid.";
                return false;
            }
        }

        target = new ServerTarget(ascii.ToLowerInvariant(), ServerTargetKind.Hostname, null);
        return true;
    }

    public static ServerTarget Parse(string input) =>
        TryParse(input, out ServerTarget? target, out string error)
            ? target!
            : throw new ArgumentException(error, nameof(input));

    private static bool IsForbiddenCharacter(char c) =>
        c is ' ' or '\\' or '/' or ';' or '&' or '|' or '`' or '$' or '<' or '>' or
        '^' or '%' or '"' or '\'' or '(' or ')' or '{' or '}' or '*' or '?' or '!' or
        '#' or '@' or '=' or '+' or ',' or '~' or '[' or ']';
}
