namespace ProxyWhy.Core;

public static class ConflictDetector
{
    public static IReadOnlyList<Conflict> Detect(
        IReadOnlyList<ProxyDecision> decisions,
        IReadOnlyList<ProbeResult> probes,
        IReadOnlyList<EnvironmentVariableSetting> environment)
    {
        var conflicts = new List<Conflict>();
        var mixed = DescribeMixed(decisions);
        if (mixed != null)
            conflicts.Add(mixed);

        foreach (var probe in probes.Where(probe => !probe.Reachable))
        {
            var fixes = new List<FixSuggestion>();
            var envHits = environment
                .Where(row => row.IsSet && row.RawValue != null && PointsAt(row.RawValue, probe.Host, probe.Port))
                .Select(row => row.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var name in envHits)
            {
                fixes.Add(Fixes.ClearUserVariable(name));
                fixes.Add(Fixes.SetxEmpty(name));
            }

            string message;
            if (probe.IsLoopback && probe.ListenerProcess == null && probe.ListenerPid == null)
            {
                message = $"{probe.Host}:{probe.Port} is not accepting connections and no process is listening. A local proxy was probably left in the settings after the proxy app closed.";
            }
            else if (probe.ListenerProcess != null)
            {
                message = $"{probe.Host}:{probe.Port} has a listener ({probe.ListenerProcess}) but did not accept a TCP connection within 1.5 seconds.";
            }
            else
            {
                message = $"{probe.Host}:{probe.Port} did not accept a TCP connection within 1.5 seconds.";
            }

            if (envHits.Count > 0)
            {
                message += " " + string.Join(", ", envHits) + $" points to {probe.Host}:{probe.Port}, where nothing is listening.";
            }

            conflicts.Add(new Conflict(message, fixes));
        }

        foreach (var canonical in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
        {
            bool Has(EnvironmentScope scope) => environment.Any(row =>
                row.IsSet && row.Scope == scope && row.Name.Equals(canonical, StringComparison.OrdinalIgnoreCase));

            var user = environment.FirstOrDefault(row =>
                row.IsSet && row.Scope == EnvironmentScope.User && row.Name.Equals(canonical, StringComparison.OrdinalIgnoreCase));
            var process = environment.FirstOrDefault(row =>
                row.IsSet && row.Scope == EnvironmentScope.Process && row.Name.Equals(canonical, StringComparison.OrdinalIgnoreCase));

            if (Has(EnvironmentScope.User) && !Has(EnvironmentScope.Process) && user != null)
            {
                conflicts.Add(new Conflict(
                    $"{canonical} is set in the user environment ({CredentialMasker.Mask(user.RawValue)}) but this process does not have it. Programs started from this session will not see it. Open a new terminal.",
                    [Fixes.ClearUserVariable(canonical), Fixes.SetxEmpty(canonical)]));
            }
            else if (Has(EnvironmentScope.Process) && !Has(EnvironmentScope.User) && !Has(EnvironmentScope.Machine) && process != null)
            {
                conflicts.Add(new Conflict(
                    $"{canonical} is only set in this process ({CredentialMasker.Mask(process.RawValue)}). A program started from the Start menu will not see it.",
                    [new FixSuggestion($"Remove-Item Env:{canonical}", "Clears the variable in this process only.", false)]));
            }
        }

        return conflicts;
    }

    private static Conflict? DescribeMixed(IReadOnlyList<ProxyDecision> decisions)
    {
        var known = decisions.Where(decision => decision.Verdict is ProxyVerdict.Proxy or ProxyVerdict.Direct or ProxyVerdict.Bypassed).ToList();
        var groups = known
            .GroupBy(decision => decision.Verdict == ProxyVerdict.Proxy && decision.Endpoint != null
                ? "proxy:" + decision.Endpoint.Host.ToLowerInvariant() + ":" + decision.Endpoint.Port
                : "direct")
            .ToList();

        if (groups.Count <= 1)
            return null;

        var clauses = groups.Select(group =>
        {
            var names = JoinPrograms(group.Select(decision => decision.Program).ToList());
            var many = group.Count() > 1;
            if (group.Key == "direct")
                return $"{names} {(many ? "go" : "goes")} DIRECT";
            var sample = group.First().Endpoint!;
            return $"{names} {(many ? "use" : "uses")} {sample.HostPort}";
        }).ToList();

        string message;
        if (clauses.Count == 2 && clauses[1].EndsWith("go DIRECT", StringComparison.Ordinal))
            message = clauses[0] + " but " + clauses[1] + ".";
        else if (clauses.Count == 2 && clauses[0].EndsWith("go DIRECT", StringComparison.Ordinal))
            message = clauses[1] + " but " + clauses[0] + ".";
        else
            message = JoinClauses(clauses) + ".";

        var fixes = known
            .Where(decision => decision.Verdict == ProxyVerdict.Proxy)
            .SelectMany(decision => decision.Fixes)
            .GroupBy(fix => fix.Command)
            .Select(group => group.First())
            .Take(6)
            .ToList();

        var winHttp = known.FirstOrDefault(decision => decision.ProgramId == "winhttp");
        var browser = known.FirstOrDefault(decision => decision.ProgramId == "chromium");
        if (winHttp?.Verdict == ProxyVerdict.Direct && browser?.Verdict == ProxyVerdict.Proxy)
            fixes.Insert(0, Fixes.WinHttpImport());

        return new Conflict(message, fixes);
    }

    private static bool PointsAt(string raw, string host, int port)
    {
        var endpoint = ProxyEndpointParser.Parse(raw);
        return endpoint != null &&
               endpoint.Host.Equals(host, StringComparison.OrdinalIgnoreCase) &&
               endpoint.Port == port;
    }

    private static string JoinPrograms(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        2 => names[0] + " and " + names[1],
        _ => string.Join(", ", names.Take(names.Count - 1)) + ", and " + names[^1]
    };

    private static string JoinClauses(IReadOnlyList<string> clauses) => clauses.Count switch
    {
        0 => "",
        1 => clauses[0],
        2 => clauses[0] + " but " + clauses[1],
        _ => string.Join(", ", clauses.Take(clauses.Count - 1)) + ", and " + clauses[^1]
    };
}
