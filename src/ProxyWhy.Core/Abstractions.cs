namespace ProxyWhy.Core;

public interface IAppLogger
{
    void Info(string message);
    void Error(string message, Exception? exception = null);
}

public sealed class NullLogger : IAppLogger
{
    public static NullLogger Instance { get; } = new();
    public void Info(string message) { }
    public void Error(string message, Exception? exception = null) { }
}

public interface IFileSystem
{
    bool FileExists(string path);
    string ReadAllText(string path);
}

public interface IProcessRunner
{
    ProcessResult Run(string fileName, IReadOnlyList<string> arguments, string? workingDirectory, int timeoutMs);
}

public sealed record ProcessResult(bool Started, int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

public interface IPacEvaluator
{
    PacEvaluation Evaluate(Uri url, bool autoDetect, string? autoConfigUrl);
}

public interface IWinInetSettingsSource
{
    WinInetSettings Read();
}

public interface IWinHttpSettingsSource
{
    WinHttpSettings Read();
}

public interface IEnvironmentReader
{
    IReadOnlyDictionary<string, string?> ReadScope(EnvironmentScope scope);
}

public interface ITcpProbe
{
    Task<bool> CanConnectAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken);
}

public interface IListenerQuery
{
    ListenerInfo? FindListener(string host, int port);
}

public sealed record ListenerInfo(int Pid, string? ProcessName, string ListenAddress);

public interface IProxyResolver
{
    string ProgramId { get; }
    string DisplayName { get; }
    Task<ProxyDecision> ResolveAsync(ResolutionRequest request, CancellationToken cancellationToken);
}

public sealed class EnvironmentCatalog
{
    public EnvironmentCatalog(
        IReadOnlyDictionary<string, string?> process,
        IReadOnlyDictionary<string, string?> user,
        IReadOnlyDictionary<string, string?> machine)
    {
        Process = process;
        User = user;
        Machine = machine;
    }

    public IReadOnlyDictionary<string, string?> Process { get; }
    public IReadOnlyDictionary<string, string?> User { get; }
    public IReadOnlyDictionary<string, string?> Machine { get; }

    public static EnvironmentCatalog FromProcess(IReadOnlyDictionary<string, string?> process) =>
        new(process, new Dictionary<string, string?>(), new Dictionary<string, string?>());

    public string? Get(string name, EnvironmentScope scope)
    {
        var source = scope switch
        {
            EnvironmentScope.User => User,
            EnvironmentScope.Machine => Machine,
            _ => Process
        };
        return Find(source, name)?.Value;
    }

    public static KeyValuePair<string, string?>? Find(IReadOnlyDictionary<string, string?> source, string name)
    {
        if (source.TryGetValue(name, out var exact))
            return new KeyValuePair<string, string?>(name, exact);

        foreach (var pair in source)
        {
            if (pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                return pair;
        }

        return null;
    }

    public string Describe(string name)
    {
        var places = new List<string>();
        if (Find(Process, name) != null)
            places.Add("this process");
        if (Find(User, name) != null)
            places.Add(@"the user environment (HKCU\Environment)");
        if (Find(Machine, name) != null)
            places.Add(@"the machine environment (HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment)");

        if (places.Count == 0)
            return $"{name} is not set";

        return $"{name} is set in {Join(places)}";
    }

    public IReadOnlyList<EnvironmentVariableSetting> ListProxyVariables(bool maskCredentials)
    {
        string[] names =
        [
            "HTTP_PROXY", "http_proxy",
            "HTTPS_PROXY", "https_proxy",
            "ALL_PROXY", "all_proxy",
            "NO_PROXY", "no_proxy"
        ];

        var rows = new List<EnvironmentVariableSetting>();
        foreach (var name in names)
        {
            rows.Add(Row(name, EnvironmentScope.Process, maskCredentials));
            rows.Add(Row(name, EnvironmentScope.User, maskCredentials));
            rows.Add(Row(name, EnvironmentScope.Machine, maskCredentials));
        }

        foreach (var extra in new[] { "PIP_PROXY", "npm_config_proxy", "npm_config_https_proxy", "npm_config_noproxy" })
        {
            foreach (var scope in new[] { EnvironmentScope.Process, EnvironmentScope.User, EnvironmentScope.Machine })
            {
                var row = Row(extra, scope, maskCredentials);
                if (row.IsSet)
                    rows.Add(row);
            }
        }

        return rows;
    }

    private EnvironmentVariableSetting Row(string name, EnvironmentScope scope, bool maskCredentials)
    {
        var source = scope switch
        {
            EnvironmentScope.User => User,
            EnvironmentScope.Machine => Machine,
            _ => Process
        };
        var found = Find(source, name);
        var location = scope switch
        {
            EnvironmentScope.User => @"HKCU\Environment",
            EnvironmentScope.Machine => @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment",
            _ => "Process"
        };

        if (found == null)
        {
            return new EnvironmentVariableSetting(name, scope, false, "not set", null, location);
        }

        var stored = found.Value.Key;
        var raw = found.Value.Value;
        var where = stored.Equals(name, StringComparison.Ordinal)
            ? location
            : $"{location} (stored as {stored}; Windows environment names are case-insensitive)";
        var display = string.IsNullOrEmpty(raw)
            ? "not set"
            : maskCredentials ? CredentialMasker.Mask(raw) : raw;
        var isSet = !string.IsNullOrEmpty(raw);
        return new EnvironmentVariableSetting(name, scope, isSet, isSet ? display : "not set", raw, where);
    }

    private static string Join(IReadOnlyList<string> parts) => parts.Count switch
    {
        1 => parts[0],
        2 => parts[0] + " and " + parts[1],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + ", and " + parts[^1]
    };
}

public sealed record ResolutionRequest(
    Uri Url,
    string? ProjectDirectory,
    WinInetSettings WinInet,
    WinHttpSettings WinHttp,
    EnvironmentCatalog Environment);
