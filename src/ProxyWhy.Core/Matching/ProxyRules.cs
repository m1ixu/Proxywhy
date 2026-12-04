namespace ProxyWhy.Core;

public static class ProxyServerParser
{
    /// <summary>
    /// WinINET / WinHTTP ProxyServer syntax.
    /// A value with no '=' applies to every scheme.
    /// "http=host:port;https=host:port;socks=host:port" is per scheme.
    /// A scheme that is missing does not borrow another scheme's proxy.
    /// socks is the fallback when the URL scheme has no entry of its own.
    /// </summary>
    public static ProxyEndpoint? ForScheme(string? proxyServer, string scheme)
    {
        if (string.IsNullOrWhiteSpace(proxyServer))
            return null;

        var text = proxyServer.Trim();
        if (!text.Contains('=', StringComparison.Ordinal))
            return ProxyEndpointParser.Parse(text);

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            if (key.Length > 0 && value.Length > 0)
                map[key] = value;
        }

        if (map.TryGetValue(scheme, out var specific))
            return ProxyEndpointParser.Parse(specific);

        if (map.TryGetValue("socks", out var socks) || map.TryGetValue("socks5", out socks))
            return ProxyEndpointParser.Parse(socks, "socks5");

        return null;
    }
}

public static class PacListParser
{
    public readonly record struct Directive(bool Direct, ProxyEndpoint? Endpoint);

    /// <summary>Parses the first WinHTTP PAC result, for example "PROXY host:8080; DIRECT".</summary>
    public static bool TryParseFirst(string? proxyList, out Directive directive)
    {
        directive = default;
        if (string.IsNullOrWhiteSpace(proxyList))
            return false;

        foreach (var part in proxyList.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = part.Trim();
            if (token.Equals("DIRECT", StringComparison.OrdinalIgnoreCase))
            {
                directive = new Directive(true, null);
                return true;
            }

            if (token.StartsWith("PROXY ", StringComparison.OrdinalIgnoreCase))
            {
                var endpoint = ProxyEndpointParser.Parse(token[6..].Trim());
                if (endpoint == null)
                    return false;
                directive = new Directive(false, endpoint);
                return true;
            }

            if (token.StartsWith("SOCKS ", StringComparison.OrdinalIgnoreCase))
            {
                var endpoint = ProxyEndpointParser.Parse(token[6..].Trim(), "socks");
                if (endpoint == null)
                    return false;
                directive = new Directive(false, endpoint);
                return true;
            }
        }

        return false;
    }
}

public enum EnvProxyProfile
{
    /// <summary>
    /// curl / git-without-config / pip fallback.
    /// http uses http_proxy then HTTP_PROXY then all_proxy.
    /// https uses https_proxy then HTTPS_PROXY then all_proxy, and never http_proxy.
    /// NO_PROXY uses curl's matcher. Lowercase wins when both casings exist as distinct variables.
    /// </summary>
    Curl,

    /// <summary>
    /// .NET 8 on Windows. Names are case-insensitive there, so tests that supply both casings
    /// still prefer the uppercase name .NET's Windows code reads, then the other casing.
    /// https does not fall back to HTTP_PROXY. NO_PROXY uses the .NET matcher.
    /// </summary>
    DotNet
}

public sealed record EnvProxySelection(
    ProxyVerdict Verdict,
    ProxyEndpoint? Endpoint,
    string? ProxyVariable,
    string? BypassVariable,
    string Summary)
{
    public bool HasProxyVariable => ProxyVariable != null;
}

public static class EnvironmentProxySelector
{
    public static EnvProxySelection Select(
        Uri url,
        IReadOnlyDictionary<string, string?> environment,
        EnvProxyProfile profile)
    {
        var (proxyNames, bypassOptions) = profile switch
        {
            EnvProxyProfile.DotNet => (DotNetNames(url), BypassMatchOptions.DotNet),
            _ => (CurlNames(url), BypassMatchOptions.Curl)
        };

        var found = First(environment, proxyNames);
        if (found == null)
        {
            return new EnvProxySelection(
                ProxyVerdict.Direct,
                null,
                null,
                null,
                "No proxy environment variables apply to this URL.");
        }

        var (name, raw) = found.Value;
        var endpoint = ProxyEndpointParser.Parse(raw);
        if (endpoint == null)
        {
            return new EnvProxySelection(
                ProxyVerdict.Unknown,
                null,
                name,
                null,
                $"{name} is set to a value that is not a proxy address.");
        }

        var bypass = First(environment, "no_proxy", "NO_PROXY");
        if (bypass is { } bypassHit &&
            BypassMatcher.IsBypassed(url, bypassHit.Value, bypassOptions))
        {
            return new EnvProxySelection(
                ProxyVerdict.Bypassed,
                null,
                name,
                bypassHit.Key,
                $"{bypassHit.Key} matches {url.Host}, so the proxy in {name} is not used.");
        }

        return new EnvProxySelection(
            ProxyVerdict.Proxy,
            endpoint,
            name,
            null,
            $"{name} is {endpoint.ToDisplayString()}.");
    }

    private static string[] CurlNames(Uri url) =>
        url.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? ["https_proxy", "HTTPS_PROXY", "all_proxy", "ALL_PROXY"]
            : ["http_proxy", "HTTP_PROXY", "all_proxy", "ALL_PROXY"];

    private static string[] DotNetNames(Uri url) =>
        url.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? ["HTTPS_PROXY", "https_proxy", "ALL_PROXY", "all_proxy"]
            : ["HTTP_PROXY", "http_proxy", "ALL_PROXY", "all_proxy"];

    public static (string Key, string Value)? First(IReadOnlyDictionary<string, string?> environment, params string[] names)
    {
        foreach (var name in names)
        {
            if (environment.TryGetValue(name, out var exact) && !string.IsNullOrWhiteSpace(exact))
                return (name, exact);
        }

        foreach (var name in names)
        {
            foreach (var pair in environment)
            {
                if (pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
                    return (pair.Key, pair.Value!);
            }
        }

        return null;
    }
}
