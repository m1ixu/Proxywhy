namespace ProxyWhy.Core;

public static class WinInetRules
{
    public static ProxyDecision Resolve(
        Uri url,
        WinInetSettings settings,
        PacEvaluation? pac,
        string programId,
        string program,
        string extraNote)
    {
        var note = JoinNotes(extraNote, settings.ReadError);
        var triedPac = settings.AutoDetect || !string.IsNullOrWhiteSpace(settings.AutoConfigUrl);

        if (pac is { Succeeded: true } && PacListParser.TryParseFirst(pac.ProxyList, out var directive))
        {
            if (directive.Direct || directive.Endpoint == null)
            {
                return ProxyDecisions.Make(
                    programId, program, ProxyVerdict.Direct, null,
                    pac.Source,
                    note,
                    $"{program} goes direct because the proxy script returned DIRECT ({pac.ProxyList}).",
                    [Fixes.OpenProxySettings()]);
            }

            return ProxyDecisions.Make(
                programId, program, ProxyVerdict.Proxy, directive.Endpoint,
                pac.Source,
                JoinNotes(note, $"PAC result: {pac.ProxyList}"),
                $"{program} uses {directive.Endpoint.ToDisplayString()} because the proxy script returned \"{pac.ProxyList}\". The first entry is the one that is used.",
                [Fixes.OpenProxySettings()]);
        }

        if (triedPac && pac is { Succeeded: false })
        {
            var pacNote = pac.WpadFoundNothing
                ? "WPAD auto-detect is on, but no proxy configuration was found."
                : $"The proxy script could not be evaluated: {pac.Error}";
            note = JoinNotes(note, pacNote);
        }

        if (!settings.ProxyEnable || string.IsNullOrWhiteSpace(settings.ProxyServer))
        {
            var why = triedPac
                ? $"{program} goes direct. Automatic proxy setup did not return a proxy, and the manual proxy is off."
                : $"{program} goes direct because the Windows proxy is off.";
            if (!settings.ProxyEnable && !string.IsNullOrWhiteSpace(settings.ProxyServer))
                why += " ProxyServer has a value, but ProxyEnable is 0, so it is not used.";

            return ProxyDecisions.Make(
                programId, program, ProxyVerdict.Direct, null,
                settings.Source,
                note,
                why,
                [Fixes.OpenProxySettings()]);
        }

        if (BypassMatcher.IsBypassed(url, settings.ProxyOverride, BypassMatchOptions.WinInet))
        {
            return ProxyDecisions.Make(
                programId, program, ProxyVerdict.Bypassed, null,
                $"ProxyOverride in {settings.Source}",
                note,
                $"{program} bypasses the proxy for {url.Host} because it matches ProxyOverride ({settings.ProxyOverride}).",
                [Fixes.OpenProxySettings()]);
        }

        var endpoint = ProxyServerParser.ForScheme(settings.ProxyServer, url.Scheme);
        if (endpoint == null)
        {
            return ProxyDecisions.Make(
                programId, program, ProxyVerdict.Direct, null,
                $"ProxyServer in {settings.Source}",
                note,
                $"{program} goes direct because ProxyServer has no {url.Scheme} proxy ({CredentialMasker.Mask(settings.ProxyServer)}).",
                [Fixes.OpenProxySettings()]);
        }

        return ProxyDecisions.Make(
            programId, program, ProxyVerdict.Proxy, endpoint,
            $"ProxyServer in {settings.Source}",
            note,
            $"{program} uses {endpoint.ToDisplayString()} because ProxyEnable is on and ProxyServer is {CredentialMasker.Mask(settings.ProxyServer)}.",
            [Fixes.OpenProxySettings()]);
    }

    private static string JoinNotes(params string?[] parts) =>
        string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
}

public static class WinHttpRules
{
    public static ProxyDecision Resolve(Uri url, WinHttpSettings settings, PacEvaluation? pac)
    {
        const string id = "winhttp";
        const string program = "WinHTTP services";

        if (!string.IsNullOrWhiteSpace(settings.ReadError))
            return ProxyDecisions.Unknown(id, program, settings.ReadError);

        if (settings.Access == WinHttpAccess.Automatic)
        {
            if (pac is { Succeeded: true } && PacListParser.TryParseFirst(pac.ProxyList, out var directive))
            {
                if (directive.Direct || directive.Endpoint == null)
                {
                    return ProxyDecisions.Make(id, program, ProxyVerdict.Direct, null, settings.Source, "",
                        "WinHTTP is set to automatic proxy detection and the script returned DIRECT.",
                        [Fixes.WinHttpReset()]);
                }

                return ProxyDecisions.Make(id, program, ProxyVerdict.Proxy, directive.Endpoint, settings.Source,
                    $"PAC result: {pac.ProxyList}",
                    $"WinHTTP services use {directive.Endpoint.ToDisplayString()} because the machine WinHTTP proxy is automatic and the script returned \"{pac.ProxyList}\".",
                    [Fixes.WinHttpReset()]);
            }

            var missing = pac?.WpadFoundNothing == true
                ? "WPAD auto-detect is on for WinHTTP, but nothing was found."
                : "WinHTTP automatic detection did not return a proxy.";
            return ProxyDecisions.Make(id, program, ProxyVerdict.Direct, null, settings.Source, missing,
                $"WinHTTP services go direct. {missing}",
                [Fixes.WinHttpImport()]);
        }

        if (settings.Access != WinHttpAccess.NamedProxy || string.IsNullOrWhiteSpace(settings.Proxy))
        {
            return ProxyDecisions.Make(id, program, ProxyVerdict.Direct, null, settings.Source,
                "Windows Update and most background services use this proxy, not the user WinINET proxy.",
                "WinHTTP services go direct because the machine WinHTTP proxy is not set. A browser proxy does not apply here until it is imported.",
                [Fixes.WinHttpImport()]);
        }

        if (BypassMatcher.IsBypassed(url, settings.Bypass, BypassMatchOptions.WinInet))
        {
            return ProxyDecisions.Make(id, program, ProxyVerdict.Bypassed, null,
                $"WinHTTP bypass list ({settings.Source})",
                "",
                $"WinHTTP services bypass the proxy for {url.Host} because it matches the WinHTTP bypass list ({settings.Bypass}).",
                [Fixes.WinHttpReset()]);
        }

        var endpoint = ProxyServerParser.ForScheme(settings.Proxy, url.Scheme);
        if (endpoint == null)
        {
            return ProxyDecisions.Make(id, program, ProxyVerdict.Direct, null, settings.Source, "",
                $"WinHTTP services go direct because the machine proxy has no {url.Scheme} entry ({CredentialMasker.Mask(settings.Proxy)}).",
                [Fixes.WinHttpReset()]);
        }

        return ProxyDecisions.Make(id, program, ProxyVerdict.Proxy, endpoint, settings.Source, "",
            $"WinHTTP services use {endpoint.ToDisplayString()} because the machine WinHTTP proxy is {CredentialMasker.Mask(settings.Proxy)}. This is separate from the user proxy in Windows Settings.",
            [Fixes.WinHttpReset()]);
    }
}

public static class GitProxyRules
{
    public static ProxyDecision Resolve(
        Uri url,
        IReadOnlyList<GitProxyEntry> entries,
        EnvironmentCatalog environment,
        bool gitWasQueried,
        bool projectFolderSelected)
    {
        const string id = "git";
        const string program = "git";
        var ignoredHttps = entries.Where(entry => entry.Key.Equals("https.proxy", StringComparison.OrdinalIgnoreCase)).ToList();
        var candidates = entries.Where(entry => !entry.Key.Equals("https.proxy", StringComparison.OrdinalIgnoreCase)).ToList();

        GitProxyEntry? best = null;
        var bestScore = -1;
        foreach (var entry in candidates)
        {
            if (!TryScore(url, entry.Key, out var score))
                continue;
            if (score >= bestScore)
            {
                best = entry;
                bestScore = score;
            }
        }

        var extra = new List<string>();
        if (!projectFolderSelected)
            extra.Add("No project folder was selected, so a repository .git/config was not read.");
        if (!gitWasQueried)
            extra.Add("git is not on PATH, so only the config files that could be opened were read. include.path was not followed.");
        if (ignoredHttps.Count > 0)
            extra.Add("https.proxy is set, but git ignores it. git reads http.proxy.");

        if (best != null)
        {
            var where = Describe(best);
            var fixes = new List<FixSuggestion> { Fixes.GitUnset(best.Scope, best.Key) };
            if (string.IsNullOrWhiteSpace(best.Value))
            {
                return ProxyDecisions.Make(id, program, ProxyVerdict.Direct, null, where, Join(extra),
                    $"git goes direct because {best.Key} is empty in {where}. An empty value turns the proxy off, and environment variables are ignored.",
                    fixes);
            }

            var endpoint = ProxyEndpointParser.Parse(best.Value);
            if (endpoint == null)
            {
                return ProxyDecisions.Unknown(id, program, $"{best.Key} in {where} is not a proxy address.");
            }

            return ProxyDecisions.Make(id, program, ProxyVerdict.Proxy, endpoint, where, Join(extra),
                $"git uses {endpoint.ToDisplayString()} because {best.Key} is set in {where}. Environment variables are ignored because of that.",
                fixes);
        }

        var selected = EnvironmentProxySelector.Select(url, environment.Process, EnvProxyProfile.Curl);
        var envFixes = selected.ProxyVariable == null
            ? []
            : Fixes.ForVariable(selected.ProxyVariable, environment);
        var decided = selected.ProxyVariable == null
            ? "git config, then environment variables"
            : environment.Describe(selected.ProxyVariable);
        var explanation = selected.Verdict switch
        {
            ProxyVerdict.Proxy => $"git uses {selected.Endpoint!.ToDisplayString()} because no http.proxy is set and {environment.Describe(selected.ProxyVariable!)}.",
            ProxyVerdict.Bypassed => $"git bypasses the proxy because no http.proxy is set and {selected.Summary}",
            _ => "git goes direct because http.proxy is not set and no proxy environment variable applies."
        };

        return ProxyDecisions.Make(id, program, selected.Verdict, selected.Endpoint, decided, Join(extra), explanation, envFixes);
    }

    private static bool TryScore(Uri url, string key, out int score)
    {
        score = -1;
        if (key.Equals("http.proxy", StringComparison.OrdinalIgnoreCase))
        {
            score = 0;
            return true;
        }

        if (!key.StartsWith("http.", StringComparison.OrdinalIgnoreCase) ||
            !key.EndsWith(".proxy", StringComparison.OrdinalIgnoreCase))
            return false;

        var pattern = key["http.".Length..^".proxy".Length];
        if (pattern.Length == 0)
            return false;
        if (!UrlPrefixScore(url, pattern, out score))
            return false;
        return true;
    }

    public static bool UrlPrefixScore(Uri url, string pattern, out int score)
    {
        score = 0;
        var candidate = pattern.Contains("://", StringComparison.Ordinal) ? pattern : url.Scheme + "://" + pattern;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var prefix))
            return false;
        if (!prefix.Scheme.Equals(url.Scheme, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!prefix.Host.Equals(url.Host, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!prefix.IsDefaultPort && prefix.Port != url.Port)
            return false;

        var prefixPath = prefix.AbsolutePath.TrimEnd('/');
        var urlPath = url.AbsolutePath.TrimEnd('/');
        if (prefixPath.Length > 0 && prefixPath != "/" &&
            !urlPath.StartsWith(prefixPath, StringComparison.OrdinalIgnoreCase))
            return false;

        score = prefix.AbsoluteUri.Length;
        return true;
    }

    private static string Describe(GitProxyEntry entry)
    {
        var file = string.IsNullOrWhiteSpace(entry.FilePath) ? entry.Scope ?? "git config" : entry.FilePath;
        return entry.Line is int line ? $"{entry.Key} in {file} (line {line})" : $"{entry.Key} in {file}";
    }

    private static string Join(IEnumerable<string> parts) => string.Join(" ", parts.Where(part => part.Length > 0));
}

public static class NpmProxyRules
{
    public static ProxyDecision Resolve(
        Uri url,
        IReadOnlyList<(string Label, IReadOnlyList<NpmSetting> Settings)> filesInPriority,
        EnvironmentCatalog environment,
        bool projectFolderSelected)
    {
        const string id = "npm";
        const string program = "npm";
        var https = url.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var notes = projectFolderSelected
            ? ""
            : "No project folder was selected, so a project .npmrc was not read.";

        var configKey = FirstConfig(environment, https ? ["npm_config_https_proxy", "npm_config_proxy"] : ["npm_config_proxy"]);
        if (configKey != null)
        {
            var endpoint = ProxyEndpointParser.Parse(configKey.Value.Value);
            if (endpoint == null)
                return ProxyDecisions.Unknown(id, program, $"{configKey.Value.Key} is not a proxy address.");

            var bypassName = FirstName(environment, "npm_config_noproxy", "NO_PROXY", "no_proxy");
            if (bypassName != null && BypassMatcher.IsBypassed(url, environment.Get(bypassName, EnvironmentScope.Process), BypassMatchOptions.Npm))
            {
                return ProxyDecisions.Make(id, program, ProxyVerdict.Bypassed, null, environment.Describe(bypassName), notes,
                    $"npm bypasses the proxy because {environment.Describe(bypassName)} matches {url.Host}.",
                    Fixes.ForVariable(bypassName, environment));
            }

            return ProxyDecisions.Make(id, program, ProxyVerdict.Proxy, endpoint, environment.Describe(configKey.Value.Key), notes,
                $"npm uses {endpoint.ToDisplayString()} because {environment.Describe(configKey.Value.Key)}. npm_config_* replaces values in .npmrc.",
                Fixes.ForVariable(configKey.Value.Key, environment));
        }

        foreach (var (label, settings) in filesInPriority)
        {
            var chosen = Choose(settings, https);
            if (chosen == null)
                continue;

            var endpoint = ProxyEndpointParser.Parse(chosen.Value);
            if (endpoint == null)
                return ProxyDecisions.Unknown(id, program, $"{chosen.Key} in {chosen.FilePath} is not a proxy address.");

            var bypass = NpmrcParser.Last(settings, "noproxy");
            if (bypass != null && BypassMatcher.IsBypassed(url, bypass.Value, BypassMatchOptions.Npm))
            {
                return ProxyDecisions.Make(id, program, ProxyVerdict.Bypassed, null,
                    $"noproxy in {bypass.FilePath} (line {bypass.Line})", notes,
                    $"npm bypasses the proxy because noproxy in {bypass.FilePath} (line {bypass.Line}) matches {url.Host}.",
                    [Fixes.NpmDelete("noproxy", label == "global")]);
            }

            var global = label == "global";
            return ProxyDecisions.Make(id, program, ProxyVerdict.Proxy, endpoint,
                $"{chosen.Key} in {chosen.FilePath} (line {chosen.Line})", notes,
                $"npm uses {endpoint.ToDisplayString()} because {chosen.Key} is set in {chosen.FilePath} (line {chosen.Line}). Environment variables are not used because of that.",
                [Fixes.NpmDelete(chosen.Key, global)]);
        }

        var selected = EnvironmentProxySelector.Select(url, environment.Process, EnvProxyProfile.Curl);
        var decided = selected.ProxyVariable == null ? ".npmrc, then environment variables" : environment.Describe(selected.ProxyVariable);
        var explanation = selected.Verdict switch
        {
            ProxyVerdict.Proxy => $"npm uses {selected.Endpoint!.ToDisplayString()} because no .npmrc proxy is set and {environment.Describe(selected.ProxyVariable!)}.",
            ProxyVerdict.Bypassed => $"npm bypasses the proxy because no .npmrc proxy is set and {selected.Summary}",
            _ => "npm goes direct because proxy and https-proxy are not set in .npmrc and no proxy environment variable applies."
        };
        var fixes = selected.ProxyVariable == null ? [] : Fixes.ForVariable(selected.ProxyVariable, environment);
        return ProxyDecisions.Make(id, program, selected.Verdict, selected.Endpoint, decided, notes, explanation, fixes);
    }

    private static NpmSetting? Choose(IReadOnlyList<NpmSetting> settings, bool https)
    {
        if (https)
            return NpmrcParser.Last(settings, "https-proxy") ?? NpmrcParser.Last(settings, "proxy");
        return NpmrcParser.Last(settings, "proxy");
    }

    private static (string Key, string Value)? FirstConfig(EnvironmentCatalog environment, IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            var value = environment.Get(name, EnvironmentScope.Process);
            if (!string.IsNullOrWhiteSpace(value))
                return (name, value);
        }

        return null;
    }

    private static string? FirstName(EnvironmentCatalog environment, params string[] names)
    {
        foreach (var name in names)
        {
            if (!string.IsNullOrWhiteSpace(environment.Get(name, EnvironmentScope.Process)))
                return name;
        }

        return null;
    }
}

public static class PipProxyRules
{
    public static ProxyDecision Resolve(
        Uri url,
        IReadOnlyList<PipSetting> settingsMostSpecificFirst,
        EnvironmentCatalog environment)
    {
        const string id = "pip";
        const string program = "pip";

        var pipProxy = environment.Get("PIP_PROXY", EnvironmentScope.Process);
        if (!string.IsNullOrWhiteSpace(pipProxy))
            return FromValue(url, pipProxy, environment.Describe("PIP_PROXY"), environment, fromEnv: true, file: null, site: false);

        foreach (var setting in settingsMostSpecificFirst)
        {
            if (!setting.Section.Equals("global", StringComparison.OrdinalIgnoreCase) && setting.Section.Length > 0)
                continue;
            if (string.IsNullOrWhiteSpace(setting.Value))
                continue;
            var site = setting.FilePath.Contains("ProgramData", StringComparison.OrdinalIgnoreCase);
            return FromValue(url, setting.Value, $"proxy in {setting.FilePath} (line {setting.Line})", environment, fromEnv: false, file: setting.FilePath, site: site);
        }

        var selected = EnvironmentProxySelector.Select(url, environment.Process, EnvProxyProfile.Curl);
        var decided = selected.ProxyVariable == null ? "pip.ini, then environment variables" : environment.Describe(selected.ProxyVariable);
        var explanation = selected.Verdict switch
        {
            ProxyVerdict.Proxy => $"pip uses {selected.Endpoint!.ToDisplayString()} because PIP_PROXY and pip.ini have no proxy and {environment.Describe(selected.ProxyVariable!)}.",
            ProxyVerdict.Bypassed => $"pip bypasses the proxy because {selected.Summary}",
            _ => "pip goes direct because PIP_PROXY, pip.ini, and the proxy environment variables are not set."
        };
        return ProxyDecisions.Make(id, program, selected.Verdict, selected.Endpoint, decided, "", explanation,
            selected.ProxyVariable == null ? [] : Fixes.ForVariable(selected.ProxyVariable, environment));
    }

    private static ProxyDecision FromValue(
        Uri url,
        string raw,
        string decidedBy,
        EnvironmentCatalog environment,
        bool fromEnv,
        string? file,
        bool site)
    {
        var endpoint = ProxyEndpointParser.Parse(raw);
        if (endpoint == null)
            return ProxyDecisions.Unknown("pip", "pip", $"{decidedBy} is not a proxy address.");

        var bypass = environment.Get("NO_PROXY", EnvironmentScope.Process) ?? environment.Get("no_proxy", EnvironmentScope.Process);
        if (!string.IsNullOrWhiteSpace(bypass) && BypassMatcher.IsBypassed(url, bypass, BypassMatchOptions.Curl))
        {
            return ProxyDecisions.Make("pip", "pip", ProxyVerdict.Bypassed, null, decidedBy, "",
                $"pip would use {endpoint.ToDisplayString()} from {decidedBy}, but NO_PROXY matches {url.Host}, so the request goes direct.",
                fromEnv ? Fixes.ForVariable("PIP_PROXY", environment) : [Fixes.PipUnset(site)]);
        }

        var fixes = fromEnv
            ? Fixes.ForVariable("PIP_PROXY", environment)
            : new[] { Fixes.PipUnset(site) };
        var ignored = fromEnv
            ? "pip.ini is ignored because PIP_PROXY is set."
            : "Environment proxy variables are ignored because pip.ini sets proxy.";
        if (fromEnv)
            ignored = "A pip.ini proxy is ignored because PIP_PROXY is set.";

        return ProxyDecisions.Make("pip", "pip", ProxyVerdict.Proxy, endpoint, decidedBy, ignored,
            $"pip uses {endpoint.ToDisplayString()} because {decidedBy}. {ignored}",
            fixes);
    }
}

public static class CurlProxyRules
{
    public static ProxyDecision Resolve(Uri url, CurlRcSettings? curlRc, EnvironmentCatalog environment)
    {
        const string id = "curl";
        const string program = "curl.exe";

        if (curlRc?.Proxy != null)
        {
            var endpoint = ProxyEndpointParser.Parse(curlRc.Proxy);
            if (endpoint == null)
                return ProxyDecisions.Unknown(id, program, $"The proxy line in {curlRc.FilePath} is not a proxy address.");

            var bypassList = curlRc.NoProxy;
            var bypassFromFile = !string.IsNullOrWhiteSpace(bypassList);
            if (!bypassFromFile)
                bypassList = environment.Get("NO_PROXY", EnvironmentScope.Process) ?? environment.Get("no_proxy", EnvironmentScope.Process);

            if (!string.IsNullOrWhiteSpace(bypassList) && BypassMatcher.IsBypassed(url, bypassList, BypassMatchOptions.Curl))
            {
                var by = bypassFromFile
                    ? $"noproxy in {curlRc.FilePath} (line {curlRc.NoProxyLine})"
                    : environment.Describe("NO_PROXY");
                return ProxyDecisions.Make(id, program, ProxyVerdict.Bypassed, null, by, "",
                    $"curl.exe bypasses the proxy for {url.Host} because {by} matches it. The proxy line in {curlRc.FilePath} is not used for this host.",
                    []);
            }

            return ProxyDecisions.Make(id, program, ProxyVerdict.Proxy, endpoint,
                $"proxy in {curlRc.FilePath} (line {curlRc.ProxyLine})",
                "A proxy line in the curl config file overrides environment variables.",
                $"curl.exe uses {endpoint.ToDisplayString()} because proxy is set in {curlRc.FilePath} (line {curlRc.ProxyLine}). Environment variables are ignored because of that.",
                []);
        }

        var selected = EnvironmentProxySelector.Select(url, environment.Process, EnvProxyProfile.Curl);
        if (curlRc != null && selected.Verdict == ProxyVerdict.Proxy && !string.IsNullOrWhiteSpace(curlRc.NoProxy) &&
            BypassMatcher.IsBypassed(url, curlRc.NoProxy, BypassMatchOptions.Curl))
        {
            return ProxyDecisions.Make(id, program, ProxyVerdict.Bypassed, null,
                $"noproxy in {curlRc.FilePath} (line {curlRc.NoProxyLine})",
                "",
                $"curl.exe bypasses the proxy for {url.Host} because noproxy in {curlRc.FilePath} (line {curlRc.NoProxyLine}) matches it.",
                []);
        }

        var decided = selected.ProxyVariable == null
            ? "curl environment variables"
            : environment.Describe(selected.ProxyVariable);
        var explanation = selected.Verdict switch
        {
            ProxyVerdict.Proxy => $"curl.exe uses {selected.Endpoint!.ToDisplayString()} because {environment.Describe(selected.ProxyVariable!)}. curl does not read the Windows proxy settings. For https, http_proxy is not used.",
            ProxyVerdict.Bypassed => $"curl.exe bypasses the proxy because {selected.Summary} curl does not read the Windows proxy settings.",
            _ => "curl.exe goes direct because http_proxy, https_proxy, and all_proxy are not set. curl does not read the Windows proxy settings."
        };
        var note = curlRc == null ? "No _curlrc or .curlrc was found in %APPDATA% or the user profile." : "";
        return ProxyDecisions.Make(id, program, selected.Verdict, selected.Endpoint, decided, note, explanation,
            selected.ProxyVariable == null ? [] : Fixes.ForVariable(selected.ProxyVariable, environment));
    }
}

public enum FirefoxMode
{
    Decision,
    System,
    Pac,
    Wpad
}

public readonly record struct FirefoxResolution(FirefoxMode Mode, ProxyDecision? Decision, string? PacUrl);

public static class FirefoxProxyRules
{
    public static FirefoxResolution Resolve(Uri url, FirefoxPrefs prefs, string prefsPath)
    {
        const string id = "firefox";
        const string program = "Firefox";
        var type = prefs.GetInt("network.proxy.type");
        var decided = $"network.proxy.type in {prefsPath}";

        if (type is null or 5)
            return new FirefoxResolution(FirefoxMode.System, null, null);

        if (type == 0)
        {
            return new FirefoxResolution(FirefoxMode.Decision, ProxyDecisions.Make(id, program, ProxyVerdict.Direct, null, decided, "",
                $"Firefox goes direct because network.proxy.type is 0 in {prefsPath}.",
                [Fixes.FirefoxUseSystem()]), null);
        }

        if (type == 4)
            return new FirefoxResolution(FirefoxMode.Wpad, null, null);

        if (type == 2)
            return new FirefoxResolution(FirefoxMode.Pac, null, prefs.Get("network.proxy.autoconfig_url"));

        if (type != 1)
        {
            return new FirefoxResolution(FirefoxMode.Decision, ProxyDecisions.Unknown(id, program, $"network.proxy.type is {type}, which Proxwhy does not recognize."), null);
        }

        var bypass = prefs.Get("network.proxy.no_proxies_on");
        if (BypassMatcher.IsBypassed(url, bypass, BypassMatchOptions.Firefox))
        {
            return new FirefoxResolution(FirefoxMode.Decision, ProxyDecisions.Make(id, program, ProxyVerdict.Bypassed, null,
                $"network.proxy.no_proxies_on in {prefsPath}", "",
                $"Firefox bypasses the proxy for {url.Host} because network.proxy.no_proxies_on is \"{bypass}\".",
                [Fixes.FirefoxUseSystem()]), null);
        }

        var https = url.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var share = prefs.GetBool("network.proxy.share_proxy_settings");
        string? host;
        int port;
        string key;
        if (share || !https)
        {
            host = prefs.Get("network.proxy.http");
            port = prefs.GetInt("network.proxy.http_port") ?? 0;
            key = "network.proxy.http";
        }
        else
        {
            host = prefs.Get("network.proxy.ssl");
            port = prefs.GetInt("network.proxy.ssl_port") ?? 0;
            key = "network.proxy.ssl";
        }

        var scheme = "http";
        if (string.IsNullOrWhiteSpace(host))
        {
            host = prefs.Get("network.proxy.socks");
            port = prefs.GetInt("network.proxy.socks_port") ?? 1080;
            var version = prefs.GetInt("network.proxy.socks_version") ?? 5;
            scheme = version == 4 ? "socks4" : "socks5";
            key = "network.proxy.socks";
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            return new FirefoxResolution(FirefoxMode.Decision, ProxyDecisions.Make(id, program, ProxyVerdict.Direct, null, decided, "",
                $"Firefox is set to manual proxy mode in {prefsPath}, but no proxy host is filled in, so this URL goes direct.",
                [Fixes.FirefoxUseSystem()]), null);
        }

        var endpoint = new ProxyEndpoint { Scheme = scheme, Host = host.Trim(), Port = port == 0 ? 80 : port };
        var shareNote = share ? " Share proxy settings is on, so the HTTP proxy is used for HTTPS too." : "";
        return new FirefoxResolution(FirefoxMode.Decision, ProxyDecisions.Make(id, program, ProxyVerdict.Proxy, endpoint,
            $"{key} in {prefsPath}", "",
            $"Firefox uses {endpoint.ToDisplayString()} because network.proxy.type is 1 and {key} is set in {prefsPath}.{shareNote}",
            [Fixes.FirefoxUseSystem()]), null);
    }
}
