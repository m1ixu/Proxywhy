using System.Diagnostics;
using System.Net;

namespace ProxyWhy.Core;

public sealed class ProxyLayerService
{
    private readonly IWinInetSettingsSource _winInet;
    private readonly IWinHttpSettingsSource _winHttp;
    private readonly IEnvironmentReader _environment;

    public ProxyLayerService(IWinInetSettingsSource winInet, IWinHttpSettingsSource winHttp, IEnvironmentReader environment)
    {
        _winInet = winInet;
        _winHttp = winHttp;
        _environment = environment;
    }

    public (ProxyLayersSnapshot Snapshot, EnvironmentCatalog Environment) Read()
    {
        WinInetSettings winInet;
        WinHttpSettings winHttp;
        try { winInet = _winInet.Read(); }
        catch (Exception ex) { winInet = new WinInetSettings { ReadError = ex.Message }; }

        try { winHttp = _winHttp.Read(); }
        catch (Exception ex) { winHttp = new WinHttpSettings { Access = WinHttpAccess.Unknown, ReadError = ex.Message }; }

        var catalog = new EnvironmentCatalog(
            SafeScope(EnvironmentScope.Process),
            SafeScope(EnvironmentScope.User),
            SafeScope(EnvironmentScope.Machine));

        return (new ProxyLayersSnapshot(winInet, winHttp, catalog.ListProxyVariables(maskCredentials: true)), catalog);
    }

    private IReadOnlyDictionary<string, string?> SafeScope(EnvironmentScope scope)
    {
        try { return _environment.ReadScope(scope); }
        catch { return new Dictionary<string, string?>(); }
    }
}

public sealed class ProxyProbeService
{
    private readonly ITcpProbe _probe;
    private readonly IListenerQuery _listeners;

    public ProxyProbeService(ITcpProbe probe, IListenerQuery listeners)
    {
        _probe = probe;
        _listeners = listeners;
    }

    public async Task<IReadOnlyList<ProbeResult>> ProbeAsync(IEnumerable<ProxyEndpoint> endpoints, CancellationToken cancellationToken)
    {
        var distinct = new List<ProxyEndpoint>();
        foreach (var endpoint in endpoints)
        {
            if (endpoint.Port <= 0 || string.IsNullOrWhiteSpace(endpoint.Host))
                continue;
            if (distinct.Any(item => item.Host.Equals(endpoint.Host, StringComparison.OrdinalIgnoreCase) && item.Port == endpoint.Port))
                continue;
            distinct.Add(endpoint);
        }

        var results = new ProbeResult[distinct.Count];
        await Task.WhenAll(distinct.Select((endpoint, index) => ProbeOne(endpoint, index, results, cancellationToken))).ConfigureAwait(false);
        return results;
    }

    private async Task ProbeOne(ProxyEndpoint endpoint, int index, ProbeResult[] results, CancellationToken cancellationToken)
    {
        var loopback = IsLoopback(endpoint.Host);
        ListenerInfo? listener = null;
        try { listener = _listeners.FindListener(endpoint.Host, endpoint.Port); }
        catch { listener = null; }

        var reachable = false;
        string? error = null;
        try
        {
            reachable = await _probe.CanConnectAsync(endpoint.Host, endpoint.Port, TimeSpan.FromMilliseconds(1500), cancellationToken).ConfigureAwait(false);
            if (!reachable)
                error = "Connection timed out or was refused.";
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        results[index] = new ProbeResult(endpoint.Host, endpoint.Port, reachable, loopback, listener?.ProcessName, listener?.Pid, error);
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
}

public static class ConnectionTester
{
    public static async Task<ConnectionTestResult> TestAsync(Uri url, ProxyDecision decision, CancellationToken cancellationToken)
    {
        if (decision.Verdict == ProxyVerdict.Unknown)
            return new ConnectionTestResult(false, null, null, TimeSpan.Zero, "There is no verdict to test.");

        if (decision.Endpoint is { IsSocks: true })
            return new ConnectionTestResult(false, null, null, TimeSpan.Zero, "This live test only supports HTTP proxies. The resolved proxy is SOCKS.");

        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        if (decision.Verdict == ProxyVerdict.Proxy && decision.Endpoint != null)
        {
            handler.UseProxy = true;
            handler.Proxy = BuildProxy(decision.Endpoint);
        }
        else
        {
            handler.UseProxy = false;
        }

        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        var watch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            watch.Stop();
            return new ConnectionTestResult(true, (int)response.StatusCode, response.ReasonPhrase, watch.Elapsed, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            watch.Stop();
            return new ConnectionTestResult(false, null, null, watch.Elapsed, ex.Message);
        }
    }

    private static WebProxy BuildProxy(ProxyEndpoint endpoint)
    {
        var proxy = new WebProxy(new Uri($"{(endpoint.Scheme is "http" or "https" ? endpoint.Scheme : "http")}://{endpoint.Host}:{endpoint.Port}"));
        if (!string.IsNullOrEmpty(endpoint.Username))
            proxy.Credentials = new NetworkCredential(endpoint.Username, endpoint.Password ?? "");
        return proxy;
    }
}

public static class PacScriptClient
{
    public static async Task<string> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            var path = new Uri(url).LocalPath;
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }
}

public sealed class ProxyCheckService
{
    private readonly IReadOnlyList<IProxyResolver> _resolvers;
    private readonly ProxyProbeService _probes;

    public ProxyCheckService(IReadOnlyList<IProxyResolver> resolvers, ProxyProbeService probes)
    {
        _resolvers = resolvers;
        _probes = probes;
    }

    public IReadOnlyList<IProxyResolver> Resolvers => _resolvers;

    public async Task<ProxyCheckResult> CheckAsync(ResolutionRequest request, ProxyLayersSnapshot layers, CancellationToken cancellationToken)
    {
        var decisions = new ProxyDecision[_resolvers.Count];
        var tasks = new Task[_resolvers.Count];
        for (var i = 0; i < _resolvers.Count; i++)
        {
            var index = i;
            tasks[index] = Capture(index, decisions, request, cancellationToken);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        var endpoints = decisions
            .Where(decision => decision.Verdict == ProxyVerdict.Proxy && decision.Endpoint != null)
            .Select(decision => decision.Endpoint!)
            .ToList();
        var probes = await _probes.ProbeAsync(endpoints, cancellationToken).ConfigureAwait(false);
        var conflicts = ConflictDetector.Detect(decisions, probes, layers.EnvironmentVariables);
        return new ProxyCheckResult(decisions, probes, conflicts);
    }

    private async Task Capture(int index, ProxyDecision[] decisions, ResolutionRequest request, CancellationToken cancellationToken)
    {
        decisions[index] = await _resolvers[index].ResolveAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
