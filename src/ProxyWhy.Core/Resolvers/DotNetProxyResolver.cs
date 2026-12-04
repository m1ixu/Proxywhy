using System.Net;

namespace ProxyWhy.Core;

public abstract class DotNetProxyResolverBase : ProxyResolverBase
{
    private readonly Func<IWebProxy> _proxyFactory;

    protected DotNetProxyResolverBase(Func<IWebProxy>? proxyFactory = null, IAppLogger? logger = null) : base(logger)
    {
        _proxyFactory = proxyFactory ?? (() => HttpClient.DefaultProxy);
    }

    protected abstract string EngineNote { get; }

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        IWebProxy proxy;
        try
        {
            proxy = _proxyFactory();
        }
        catch (Exception ex)
        {
            return ProxyDecisions.Unknown(ProgramId, DisplayName, ex.Message);
        }

        var bypassed = SafeBypassed(proxy, request.Url);
        var proxyUri = SafeGetProxy(proxy, request.Url);
        var endpoint = ToEndpoint(proxyUri, request.Url);
        var usingProxy = !bypassed && endpoint != null && !SameDestination(proxyUri, request.Url);

        var env = EnvironmentProxySelector.Select(request.Url, request.Environment.Process, EnvProxyProfile.DotNet);
        var manual = ProxyServerParser.ForScheme(request.WinInet.ProxyServer, request.Url.Scheme);
        var envConfigured = env.HasProxyVariable;
        var anyEnvProxy = HasAnyProxyVariable(request.Environment);

        var winInetBypass = !anyEnvProxy && request.WinInet.ProxyEnable &&
            BypassMatcher.IsBypassed(request.Url, request.WinInet.ProxyOverride, BypassMatchOptions.WinInet);
        ProxyVerdict verdict;
        ProxyEndpoint? used = null;
        if (usingProxy && endpoint != null)
        {
            verdict = ProxyVerdict.Proxy;
            used = endpoint;
        }
        else if (env.Verdict == ProxyVerdict.Bypassed || winInetBypass)
        {
            verdict = ProxyVerdict.Bypassed;
        }
        else
        {
            verdict = ProxyVerdict.Direct;
        }

        var (decidedBy, explanation, fixes) = Explain(request, verdict, used, env, manual, envConfigured, anyEnvProxy);
        return ProxyDecisions.Make(ProgramId, DisplayName, verdict, used, decidedBy, EngineNote, explanation, fixes);
    }

    private (string DecidedBy, string Explanation, IReadOnlyList<FixSuggestion> Fixes) Explain(
        ResolutionRequest request,
        ProxyVerdict verdict,
        ProxyEndpoint? used,
        EnvProxySelection env,
        ProxyEndpoint? manual,
        bool envConfigured,
        bool anyEnvProxy)
    {
        if (!envConfigured && anyEnvProxy && verdict == ProxyVerdict.Direct)
        {
            return (
                "HttpClient.DefaultProxy",
                $"{DisplayName} goes direct for this {request.Url.Scheme} URL. A proxy environment variable is set, but none applies to {request.Url.Scheme}. .NET does not use HTTP_PROXY for https, and it ignores WinINET while any proxy variable is set. {EngineNote}",
                []);
        }

        if (envConfigured && env.Verdict == ProxyVerdict.Bypassed && verdict is ProxyVerdict.Bypassed or ProxyVerdict.Direct)
        {
            return (
                request.Environment.Describe(env.BypassVariable ?? env.ProxyVariable!),
                $"{DisplayName} bypasses the proxy because {env.Summary} While a proxy environment variable is set, .NET does not consult the Windows proxy settings. {EngineNote}",
                Fixes.ForVariable(env.ProxyVariable!, request.Environment));
        }

        if (envConfigured && env.Endpoint != null && used != null && env.Endpoint.SameProxy(used))
        {
            return (
                request.Environment.Describe(env.ProxyVariable!),
                $"{DisplayName} uses {used.ToDisplayString()} because {request.Environment.Describe(env.ProxyVariable!)}. Windows proxy settings are ignored while that variable is set. {EngineNote}",
                Fixes.ForVariable(env.ProxyVariable!, request.Environment));
        }

        if (envConfigured && verdict == ProxyVerdict.Direct && env.Verdict == ProxyVerdict.Direct)
        {
            var scheme = request.Url.Scheme;
            return (
                "HttpClient.DefaultProxy",
                $"{DisplayName} goes direct. {env.Summary} On .NET, {scheme} does not borrow the other scheme's proxy variable, and WinINET is not used once any proxy variable is set. {EngineNote}",
                env.ProxyVariable == null ? [] : Fixes.ForVariable(env.ProxyVariable, request.Environment));
        }

        if (!envConfigured && request.WinInet.ProxyEnable && manual != null &&
            BypassMatcher.IsBypassed(request.Url, request.WinInet.ProxyOverride, BypassMatchOptions.WinInet) &&
            verdict is ProxyVerdict.Bypassed or ProxyVerdict.Direct)
        {
            return (
                $"ProxyOverride in {request.WinInet.Source}",
                $"{DisplayName} bypasses the proxy for {request.Url.Host} because it matches ProxyOverride ({request.WinInet.ProxyOverride}). No proxy environment variable is set, so .NET uses WinINET. {EngineNote}",
                [Fixes.OpenProxySettings()]);
        }

        if (!envConfigured && used != null && manual != null && manual.SameProxy(used))
        {
            return (
                $"ProxyServer in {request.WinInet.Source}",
                $"{DisplayName} uses {used.ToDisplayString()} because no proxy environment variable is set and WinINET ProxyServer is {CredentialMasker.Mask(request.WinInet.ProxyServer)}. {EngineNote}",
                [Fixes.OpenProxySettings()]);
        }

        if (!envConfigured && (request.WinInet.AutoDetect || !string.IsNullOrWhiteSpace(request.WinInet.AutoConfigUrl)) && used != null)
        {
            var script = string.IsNullOrWhiteSpace(request.WinInet.AutoConfigUrl) ? "WPAD" : request.WinInet.AutoConfigUrl;
            return (
                script!,
                $"{DisplayName} uses {used.ToDisplayString()} from the Windows automatic proxy ({script}). HttpClient.DefaultProxy evaluated it. {EngineNote}",
                [Fixes.OpenProxySettings()]);
        }

        if (verdict == ProxyVerdict.Direct)
        {
            return (
                "HttpClient.DefaultProxy",
                $"{DisplayName} goes direct. HttpClient.DefaultProxy found no environment proxy and no WinINET proxy for this URL. {EngineNote}",
                []);
        }

        var shown = used?.ToDisplayString() ?? "a proxy";
        return (
            "HttpClient.DefaultProxy",
            $"{DisplayName} uses {shown}. HttpClient.DefaultProxy returned that answer. {EngineNote}",
            used == null ? [] : [Fixes.OpenProxySettings()]);
    }

    private static bool HasAnyProxyVariable(EnvironmentCatalog environment)
    {
        foreach (var name in new[] { "HTTP_PROXY", "http_proxy", "HTTPS_PROXY", "https_proxy", "ALL_PROXY", "all_proxy" })
        {
            if (!string.IsNullOrWhiteSpace(environment.Get(name, EnvironmentScope.Process)))
                return true;
        }

        return false;
    }

    private static bool SafeBypassed(IWebProxy proxy, Uri url)
    {
        try { return proxy.IsBypassed(url); }
        catch { return false; }
    }

    private static Uri? SafeGetProxy(IWebProxy proxy, Uri url)
    {
        try { return proxy.GetProxy(url); }
        catch { return null; }
    }

    private static bool SameDestination(Uri? proxyUri, Uri destination) =>
        proxyUri == null || (
            proxyUri.Host.Equals(destination.Host, StringComparison.OrdinalIgnoreCase) &&
            proxyUri.Port == destination.Port &&
            proxyUri.Scheme.Equals(destination.Scheme, StringComparison.OrdinalIgnoreCase));

    private static ProxyEndpoint? ToEndpoint(Uri? proxyUri, Uri destination)
    {
        if (proxyUri == null || SameDestination(proxyUri, destination))
            return null;
        if (string.IsNullOrEmpty(proxyUri.Host))
            return null;

        string? user = null;
        string? password = null;
        if (!string.IsNullOrEmpty(proxyUri.UserInfo))
        {
            var info = Uri.UnescapeDataString(proxyUri.UserInfo);
            var colon = info.IndexOf(':');
            if (colon < 0)
                user = info;
            else
            {
                user = info[..colon];
                password = info[(colon + 1)..];
            }
        }

        return new ProxyEndpoint
        {
            Scheme = proxyUri.Scheme,
            Host = proxyUri.Host,
            Port = proxyUri.Port,
            Username = user,
            Password = password
        };
    }
}

public sealed class DotNetHttpClientProxyResolver : DotNetProxyResolverBase
{
    public DotNetHttpClientProxyResolver(Func<IWebProxy>? proxyFactory = null, IAppLogger? logger = null)
        : base(proxyFactory, logger) { }

    public override string ProgramId => "dotnet";
    public override string DisplayName => ".NET HttpClient";
    protected override string EngineNote =>
        ".NET HttpClient on Windows checks environment variables first and otherwise uses the WinINET settings, including a PAC file.";
}

public sealed class PowerShell7ProxyResolver : DotNetProxyResolverBase
{
    public PowerShell7ProxyResolver(Func<IWebProxy>? proxyFactory = null, IAppLogger? logger = null)
        : base(proxyFactory, logger) { }

    public override string ProgramId => "pwsh";
    public override string DisplayName => "PowerShell 7";
    protected override string EngineNote =>
        "PowerShell 7 Invoke-WebRequest uses .NET HttpClient, so it follows those rules rather than Windows PowerShell 5.1.";
}
