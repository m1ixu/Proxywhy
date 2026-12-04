using System.Text.RegularExpressions;

namespace ProxyWhy.Core;

public static partial class CredentialMasker
{
    public static string Mask(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? "";

        var masked = SchemeUserPass().Replace(value, "$1***:***@");
        masked = SchemeUserOnly().Replace(masked, match =>
            match.Groups[2].Value is "***" or "***:***"
                ? match.Value
                : match.Groups[1].Value + "***@");
        masked = BareUserPass().Replace(masked, "$1***:***@");
        return masked;
    }

    [GeneratedRegex(@"(?i)([a-z][a-z0-9+.-]*://)([^/\s:@]+):([^/\s@]*)@", RegexOptions.CultureInvariant)]
    private static partial Regex SchemeUserPass();

    [GeneratedRegex(@"(?i)([a-z][a-z0-9+.-]*://)([^/\s:@]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex SchemeUserOnly();

    [GeneratedRegex(@"(^|[\s;])([^/\s:@]+):([^/\s@]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex BareUserPass();
}

public static class UrlNormalizer
{
    public static Uri Normalize(string input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0)
            throw new FormatException("Enter a URL.");

        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            throw new FormatException("That is not a valid URL.");

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            throw new FormatException("Only http and https URLs are supported.");

        if (string.IsNullOrEmpty(uri.IdnHost) && string.IsNullOrEmpty(uri.Host))
            throw new FormatException("The URL needs a host name.");

        return uri;
    }
}

public static class ProxyEndpointParser
{
    public static ProxyEndpoint? Parse(string? text, string defaultScheme = "http")
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var value = text.Trim().Trim('"').Trim();
        if (value.Length == 0 || value.Equals("DIRECT", StringComparison.OrdinalIgnoreCase))
            return null;

        var scheme = defaultScheme;
        var rest = value;
        var schemeSplit = value.IndexOf("://", StringComparison.Ordinal);
        if (schemeSplit > 0)
        {
            scheme = value[..schemeSplit].ToLowerInvariant();
            rest = value[(schemeSplit + 3)..];
        }

        string? username = null;
        string? password = null;
        var at = rest.LastIndexOf('@');
        if (at >= 0)
        {
            var userInfo = Uri.UnescapeDataString(rest[..at]);
            rest = rest[(at + 1)..];
            var colon = userInfo.IndexOf(':');
            if (colon < 0)
            {
                username = userInfo;
            }
            else
            {
                username = userInfo[..colon];
                password = userInfo[(colon + 1)..];
            }
        }

        string host;
        var port = DefaultPort(scheme);
        var portExplicit = false;

        if (rest.StartsWith('['))
        {
            var end = rest.IndexOf(']');
            if (end < 0)
                return null;
            host = rest[1..end];
            if (end + 1 < rest.Length && rest[end + 1] == ':' &&
                int.TryParse(rest[(end + 2)..], out var parsed))
            {
                port = parsed;
                portExplicit = true;
            }
        }
        else
        {
            var colon = rest.LastIndexOf(':');
            if (colon > 0 && int.TryParse(rest[(colon + 1)..], out var parsed) && parsed is >= 0 and <= 65535)
            {
                host = rest[..colon];
                port = parsed;
                portExplicit = true;
            }
            else
            {
                host = rest;
            }
        }

        host = host.Trim();
        if (host.Length == 0)
            return null;

        if (!portExplicit && port == 0)
            port = DefaultPort(scheme);

        return new ProxyEndpoint
        {
            Scheme = scheme,
            Host = host,
            Port = port,
            Username = string.IsNullOrEmpty(username) ? null : username,
            Password = password
        };
    }

    private static int DefaultPort(string scheme) => scheme.ToLowerInvariant() switch
    {
        "https" => 443,
        "socks" or "socks4" or "socks4a" or "socks5" => 1080,
        _ => 80
    };
}
