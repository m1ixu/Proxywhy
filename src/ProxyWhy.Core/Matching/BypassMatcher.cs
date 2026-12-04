using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace ProxyWhy.Core;

/// <summary>
/// How a program tokenizes and compares a bypass / NO_PROXY list.
/// The quirks below follow the real implementations, not one shared guess.
/// </summary>
public enum BypassListStyle
{
    /// <summary>Split on every separator character and trim each token.</summary>
    Split,

    /// <summary>
    /// curl 8.11 <c>Curl_check_noproxy</c>: the whole value "*" matches every host.
    /// Otherwise tokens are comma-separated, with whitespace only trimmed around commas.
    /// A space ends a token; if a comma does not follow, the rest of the list is ignored.
    /// "*.example.com" is NOT a glob. A leading dot is stripped, then the token is a domain suffix.
    /// CIDR is tested only when the target host is an IP. Ports are ignored.
    /// </summary>
    Curl
}

public sealed class BypassMatchOptions
{
    public BypassListStyle Style { get; init; } = BypassListStyle.Split;
    public char[] Separators { get; init; } = [';', ',', ' '];
    public bool SupportLocalToken { get; init; }
    public bool SupportWildcard { get; init; }
    public bool SupportLeadingDot { get; init; }
    /// <summary>"example.com" matches that host and any host ending in ".example.com".</summary>
    public bool SuffixMatch { get; init; }
    public bool SupportCidr { get; init; }
    public bool SupportPort { get; init; }
    public bool SupportSchemePrefix { get; init; }
    /// <summary>A token that is exactly "*" matches every host. curl only does this when the entire list is "*".</summary>
    public bool AsteriskMatchesAll { get; init; }
    public bool IgnoreTrailingDotOnHost { get; init; }

    /// <summary>
    /// WinINET ProxyOverride. Semicolon-separated globs, optional scheme and port, and the &lt;local&gt; token.
    /// A leading dot is literal. There is no CIDR and no implicit domain suffix.
    /// </summary>
    public static BypassMatchOptions WinInet { get; } = new()
    {
        Separators = [';', ' ', ','],
        SupportLocalToken = true,
        SupportWildcard = true,
        SupportLeadingDot = false,
        SuffixMatch = false,
        SupportCidr = false,
        SupportPort = true,
        SupportSchemePrefix = true,
        AsteriskMatchesAll = true
    };

    /// <summary>curl NO_PROXY. See <see cref="BypassListStyle.Curl"/>.</summary>
    public static BypassMatchOptions Curl { get; } = new()
    {
        Style = BypassListStyle.Curl,
        SupportLocalToken = false,
        SupportWildcard = false,
        SupportLeadingDot = true,
        SuffixMatch = true,
        SupportCidr = true,
        SupportPort = false,
        SupportSchemePrefix = false,
        AsteriskMatchesAll = false,
        IgnoreTrailingDotOnHost = true
    };

    /// <summary>
    /// Firefox network.proxy.no_proxies_on. Comma and whitespace separated.
    /// Suffix match, &lt;local&gt;, optional port, and CIDR. Globs are not supported.
    /// </summary>
    public static BypassMatchOptions Firefox { get; } = new()
    {
        Separators = [',', ' ', ';', '\t'],
        SupportLocalToken = true,
        SupportWildcard = false,
        SupportLeadingDot = true,
        SuffixMatch = true,
        SupportCidr = true,
        SupportPort = true,
        SupportSchemePrefix = false,
        AsteriskMatchesAll = false
    };

    /// <summary>
    /// .NET 8 HttpEnvironmentProxy. Comma-separated only.
    /// ".example.com" matches example.com and hosts that end with ".example.com".
    /// Every other entry is an exact host match. "*" does not match all hosts.
    /// No CIDR, port, scheme, or &lt;local&gt;.
    /// </summary>
    public static BypassMatchOptions DotNet { get; } = new()
    {
        Separators = [','],
        SupportLocalToken = false,
        SupportWildcard = false,
        SupportLeadingDot = true,
        SuffixMatch = false,
        SupportCidr = false,
        SupportPort = false,
        SupportSchemePrefix = false,
        AsteriskMatchesAll = false
    };

    /// <summary>npm noproxy / proxy-from-env style: comma-separated, "*" matches all, domain suffix, no CIDR.</summary>
    public static BypassMatchOptions Npm { get; } = new()
    {
        Separators = [','],
        SupportLocalToken = false,
        SupportWildcard = false,
        SupportLeadingDot = true,
        SuffixMatch = true,
        SupportCidr = false,
        SupportPort = false,
        SupportSchemePrefix = false,
        AsteriskMatchesAll = true
    };
}

public static class BypassMatcher
{
    public static bool IsBypassed(Uri uri, string? bypassList, BypassMatchOptions options) =>
        IsBypassed(uri.IdnHost.Length > 0 ? uri.IdnHost : uri.Host, uri.Port, uri.Scheme, bypassList, options);

    public static bool IsBypassed(string host, int port, string scheme, string? bypassList, BypassMatchOptions options)
    {
        if (string.IsNullOrWhiteSpace(bypassList) || string.IsNullOrWhiteSpace(host))
            return false;

        host = host.Trim().Trim('[', ']');
        if (options.IgnoreTrailingDotOnHost)
            host = host.TrimEnd('.');

        if (options.Style == BypassListStyle.Curl && bypassList.Trim() == "*")
            return true;

        foreach (var raw in Enumerate(bypassList, options))
        {
            if (TokenMatches(host, port, scheme, raw, options))
                return true;
        }

        return false;
    }

    private static IEnumerable<string> Enumerate(string bypassList, BypassMatchOptions options)
    {
        if (options.Style == BypassListStyle.Curl)
        {
            var p = 0;
            while (p < bypassList.Length)
            {
                while (p < bypassList.Length && char.IsWhiteSpace(bypassList[p]))
                    p++;
                if (p >= bypassList.Length)
                    yield break;

                var start = p;
                while (p < bypassList.Length && !char.IsWhiteSpace(bypassList[p]) && bypassList[p] != ',')
                    p++;
                var token = bypassList[start..p];
                if (token.Length > 0)
                    yield return token;

                while (p < bypassList.Length && char.IsWhiteSpace(bypassList[p]))
                    p++;
                if (p >= bypassList.Length)
                    yield break;
                if (bypassList[p] != ',')
                    yield break;
                while (p < bypassList.Length && bypassList[p] == ',')
                    p++;
            }

            yield break;
        }

        var current = new List<char>();
        foreach (var ch in bypassList)
        {
            if (options.Separators.Contains(ch))
            {
                var token = new string(current.ToArray()).Trim();
                current.Clear();
                if (token.Length > 0)
                    yield return token;
            }
            else
            {
                current.Add(ch);
            }
        }

        var last = new string(current.ToArray()).Trim();
        if (last.Length > 0)
            yield return last;
    }

    private static bool TokenMatches(string host, int port, string scheme, string pattern, BypassMatchOptions options)
    {
        var token = pattern.Trim();
        if (token.Length == 0)
            return false;

        if (options.SupportSchemePrefix)
        {
            var sep = token.IndexOf("://", StringComparison.Ordinal);
            if (sep > 0)
            {
                var tokenScheme = token[..sep];
                if (!tokenScheme.Equals(scheme, StringComparison.OrdinalIgnoreCase))
                    return false;
                token = token[(sep + 3)..];
            }
        }

        if (options.SupportLocalToken && token.Equals("<local>", StringComparison.OrdinalIgnoreCase))
            return IsPlainHostname(host);

        int? tokenPort = null;
        if (options.SupportPort)
            token = SplitPort(token, out tokenPort);

        if (tokenPort is int required && required != port)
            return false;

        if (token.Length == 0)
            return false;

        if (options.AsteriskMatchesAll && token == "*")
            return true;

        if (options.SupportCidr && token.Contains('/', StringComparison.Ordinal))
            return CidrMatches(host, token);

        if (options.SupportLeadingDot && token.StartsWith('.'))
        {
            var bare = token[1..];
            if (bare.Length == 0)
                return false;
            return host.Equals(bare, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(token, StringComparison.OrdinalIgnoreCase);
        }

        if (options.SupportWildcard && token.Contains('*') || (options.SupportWildcard && token.Contains('?')))
            return Glob(host, token);

        if (options.SuffixMatch)
        {
            return host.Equals(token, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + token, StringComparison.OrdinalIgnoreCase);
        }

        return host.Equals(token, StringComparison.OrdinalIgnoreCase);
    }

    private static string SplitPort(string token, out int? port)
    {
        port = null;
        if (token.StartsWith('['))
        {
            var end = token.IndexOf(']');
            if (end < 0)
                return token;
            var host = token[1..end];
            if (end + 2 <= token.Length && token[end + 1] == ':' &&
                int.TryParse(token[(end + 2)..], out var parsed) && parsed is >= 0 and <= 65535)
            {
                port = parsed;
            }

            return host;
        }

        var colon = token.LastIndexOf(':');
        if (colon <= 0 || token.IndexOf(':') != colon)
            return token;
        if (!int.TryParse(token[(colon + 1)..], out var p) || p is < 0 or > 65535)
            return token;
        port = p;
        return token[..colon];
    }

    private static bool IsPlainHostname(string host)
    {
        if (host.Contains('.', StringComparison.Ordinal))
            return false;
        if (IPAddress.TryParse(host, out _))
            return false;
        return true;
    }

    private static bool Glob(string host, string pattern)
    {
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$";
        return Regex.IsMatch(host, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool CidrMatches(string host, string cidr)
    {
        var slash = cidr.LastIndexOf('/');
        if (slash <= 0 || slash == cidr.Length - 1)
            return false;
        if (!IPAddress.TryParse(host, out var hostIp))
            return false;
        if (!IPAddress.TryParse(cidr[..slash], out var network))
            return false;
        if (!int.TryParse(cidr[(slash + 1)..], out var prefix))
            return false;
        if (hostIp.AddressFamily != network.AddressFamily)
            return false;

        var hostBytes = hostIp.GetAddressBytes();
        var networkBytes = network.GetAddressBytes();
        var max = hostBytes.Length * 8;
        if (prefix < 0 || prefix > max)
            return false;

        var full = prefix / 8;
        var rem = prefix % 8;
        for (var i = 0; i < full; i++)
        {
            if (hostBytes[i] != networkBytes[i])
                return false;
        }

        if (rem == 0)
            return true;

        var mask = (byte)(0xFF << (8 - rem));
        return (hostBytes[full] & mask) == (networkBytes[full] & mask);
    }
}
