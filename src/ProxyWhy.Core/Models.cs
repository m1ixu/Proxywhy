namespace ProxyWhy.Core;

public enum ProxyVerdict
{
    Proxy,
    Direct,
    Bypassed,
    Unknown
}

public enum EnvironmentScope
{
    Process,
    User,
    Machine
}

public enum WinHttpAccess
{
    NoProxy,
    NamedProxy,
    Automatic,
    Unknown
}

/// <summary>A proxy endpoint. Display text never includes credentials.</summary>
public sealed record ProxyEndpoint
{
    public required string Scheme { get; init; }
    public required string Host { get; init; }
    public required int Port { get; init; }
    public string? Username { get; init; }
    public string? Password { get; init; }

    public bool IsSocks =>
        Scheme.StartsWith("socks", StringComparison.OrdinalIgnoreCase);

    public string HostPort => Port > 0 ? $"{Host}:{Port}" : Host;

    public string ToDisplayString() => Format(maskCredentials: true);

    public string ToRawString() => Format(maskCredentials: false);

    public string Format(bool maskCredentials)
    {
        var auth = "";
        if (!string.IsNullOrEmpty(Username) || Password != null)
        {
            auth = maskCredentials
                ? (Password != null ? "***:***@" : "***@")
                : Password != null
                    ? $"{Username}:{Password}@"
                    : $"{Username}@";
        }

        var port = Port > 0 ? $":{Port}" : "";
        return $"{Scheme}://{auth}{Host}{port}";
    }

    public bool SameProxy(ProxyEndpoint? other) =>
        other != null
        && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase)
        && Port == other.Port;
}

public sealed record FixSuggestion(string Command, string Description, bool NeedsAdmin);

public sealed record ProxyDecision
{
    public required string ProgramId { get; init; }
    public required string Program { get; init; }
    public required ProxyVerdict Verdict { get; init; }
    public required string ProxyUsed { get; init; }
    public required string DecidedBy { get; init; }
    public required string Notes { get; init; }
    public required string Explanation { get; init; }
    public required IReadOnlyList<FixSuggestion> Fixes { get; init; }
    public ProxyEndpoint? Endpoint { get; init; }
    public bool CanLiveTest { get; init; }
}

public static class ProxyDecisions
{
    public static ProxyDecision Make(
        string programId,
        string program,
        ProxyVerdict verdict,
        ProxyEndpoint? endpoint,
        string decidedBy,
        string notes,
        string explanation,
        IReadOnlyList<FixSuggestion>? fixes = null)
    {
        var proxyUsed = verdict == ProxyVerdict.Proxy && endpoint != null
            ? endpoint.ToDisplayString()
            : "—";

        var canLiveTest = verdict is ProxyVerdict.Direct or ProxyVerdict.Bypassed
            || (verdict == ProxyVerdict.Proxy && endpoint is { IsSocks: false, Port: > 0 });

        return new ProxyDecision
        {
            ProgramId = programId,
            Program = program,
            Verdict = verdict,
            ProxyUsed = proxyUsed,
            DecidedBy = decidedBy,
            Notes = notes,
            Explanation = explanation,
            Fixes = fixes ?? [],
            Endpoint = verdict == ProxyVerdict.Proxy ? endpoint : null,
            CanLiveTest = canLiveTest
        };
    }

    public static ProxyDecision Unknown(string programId, string program, string reason) =>
        Make(
            programId,
            program,
            ProxyVerdict.Unknown,
            null,
            "—",
            reason,
            $"{program} could not be checked: {reason}",
            []);
}

public sealed record WinInetSettings
{
    public bool ProxyEnable { get; init; }
    public string? ProxyServer { get; init; }
    public string? ProxyOverride { get; init; }
    public string? AutoConfigUrl { get; init; }
    public bool AutoDetect { get; init; }
    public string Source { get; init; } = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    public string? ReadError { get; init; }

    public static WinInetSettings Empty { get; } = new();
}

public sealed record WinHttpSettings
{
    public WinHttpAccess Access { get; init; } = WinHttpAccess.NoProxy;
    public string? Proxy { get; init; }
    public string? Bypass { get; init; }
    public string Source { get; init; } = "WinHTTP machine proxy (netsh winhttp)";
    public string? ReadError { get; init; }

    public static WinHttpSettings Empty { get; } = new() { Access = WinHttpAccess.NoProxy };
}

public sealed record EnvironmentVariableSetting(
    string Name,
    EnvironmentScope Scope,
    bool IsSet,
    string DisplayValue,
    string? RawValue,
    string Location);

public sealed record ProxyLayersSnapshot(
    WinInetSettings WinInet,
    WinHttpSettings WinHttp,
    IReadOnlyList<EnvironmentVariableSetting> EnvironmentVariables);

public sealed record PacEvaluation
{
    public bool Succeeded { get; init; }
    public string? ProxyList { get; init; }
    public string? Error { get; init; }
    public bool WpadFoundNothing { get; init; }
    public string Source { get; init; } = "";
}

public sealed record Conflict(string Message, IReadOnlyList<FixSuggestion> Fixes);

public sealed record ProbeResult(
    string Host,
    int Port,
    bool Reachable,
    bool IsLoopback,
    string? ListenerProcess,
    int? ListenerPid,
    string? Error);

public sealed record ProxyCheckResult(
    IReadOnlyList<ProxyDecision> Decisions,
    IReadOnlyList<ProbeResult> Probes,
    IReadOnlyList<Conflict> Conflicts);

public sealed record ProxyReport(
    DateTimeOffset GeneratedAt,
    string Url,
    string? ProjectDirectory,
    ProxyLayersSnapshot Layers,
    IReadOnlyList<ProxyDecision> Decisions,
    IReadOnlyList<ProbeResult> Probes,
    IReadOnlyList<Conflict> Conflicts);

public sealed record ConnectionTestResult(
    bool Connected,
    int? StatusCode,
    string? ReasonPhrase,
    TimeSpan Elapsed,
    string? Error);
