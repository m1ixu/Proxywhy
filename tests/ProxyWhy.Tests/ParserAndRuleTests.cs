namespace ProxyWhy.Tests;

public class ProxyServerParserTests
{
    [Theory]
    [InlineData("127.0.0.1:8080", "https", "127.0.0.1", 8080, "http")]
    [InlineData("http=10.0.0.1:80;https=10.0.0.2:443", "https", "10.0.0.2", 443, "http")]
    [InlineData("http=10.0.0.1:80;https=10.0.0.2:443", "http", "10.0.0.1", 80, "http")]
    [InlineData("http=10.0.0.1:80;socks=127.0.0.1:1080", "https", "127.0.0.1", 1080, "socks5")]
    [InlineData("  https=10.0.0.2:8443 ; http=10.0.0.1:8080 ", "https", "10.0.0.2", 8443, "http")]
    [InlineData("https=http://user:secret@10.0.0.2:8443", "https", "10.0.0.2", 8443, "http")]
    public void Parses_per_protocol_server(string text, string scheme, string host, int port, string proxyScheme)
    {
        var endpoint = ProxyServerParser.ForScheme(text, scheme);
        Assert.NotNull(endpoint);
        Assert.Equal(host, endpoint!.Host);
        Assert.Equal(port, endpoint.Port);
        Assert.Equal(proxyScheme, endpoint.Scheme);
    }

    [Fact]
    public void Missing_scheme_does_not_borrow_another_protocol()
    {
        Assert.Null(ProxyServerParser.ForScheme("http=10.0.0.1:80", "https"));
    }

    [Fact]
    public void Blank_server_is_null()
    {
        Assert.Null(ProxyServerParser.ForScheme("  ", "https"));
        Assert.Null(ProxyServerParser.ForScheme(null, "http"));
    }
}

public class CredentialMaskerTests
{
    [Theory]
    [InlineData("http://user:pass@127.0.0.1:8080", "http://***:***@127.0.0.1:8080")]
    [InlineData("http://user@127.0.0.1:8080", "http://***@127.0.0.1:8080")]
    [InlineData("127.0.0.1:8080", "127.0.0.1:8080")]
    [InlineData("user:pass@127.0.0.1:8080", "***:***@127.0.0.1:8080")]
    [InlineData("https=http://alice:secret@proxy:8080;http=10.0.0.1:80", "https=http://***:***@proxy:8080;http=10.0.0.1:80")]
    public void Masks_userinfo_only(string input, string expected) =>
        Assert.Equal(expected, CredentialMasker.Mask(input));
}

public class EnvironmentProxySelectorTests
{
    private static Dictionary<string, string?> Env(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => (string?)pair.Value);

    [Fact]
    public void Curl_https_ignores_http_proxy()
    {
        var selected = EnvironmentProxySelector.Select(Url(), Env(("http_proxy", "http://127.0.0.1:1")), EnvProxyProfile.Curl);
        Assert.Equal(ProxyVerdict.Direct, selected.Verdict);
    }

    [Fact]
    public void Curl_https_uses_https_proxy_before_all_proxy()
    {
        var selected = EnvironmentProxySelector.Select(
            Url(),
            Env(("https_proxy", "http://127.0.0.1:9"), ("all_proxy", "http://127.0.0.1:8")),
            EnvProxyProfile.Curl);
        Assert.Equal("https_proxy", selected.ProxyVariable);
        Assert.Equal(9, selected.Endpoint!.Port);
    }

    [Fact]
    public void Curl_https_falls_back_to_all_proxy()
    {
        var selected = EnvironmentProxySelector.Select(Url(), Env(("ALL_PROXY", "http://10.0.0.1:3128")), EnvProxyProfile.Curl);
        Assert.Equal(ProxyVerdict.Proxy, selected.Verdict);
        Assert.Equal("ALL_PROXY", selected.ProxyVariable);
    }

    [Fact]
    public void Curl_http_prefers_lowercase_when_both_exist()
    {
        var selected = EnvironmentProxySelector.Select(
            new Uri("http://example.com"),
            Env(("http_proxy", "http://127.0.0.1:1"), ("HTTP_PROXY", "http://127.0.0.1:2")),
            EnvProxyProfile.Curl);
        Assert.Equal("http_proxy", selected.ProxyVariable);
        Assert.Equal(1, selected.Endpoint!.Port);
    }

    [Fact]
    public void Curl_no_proxy_star_bypasses()
    {
        var selected = EnvironmentProxySelector.Select(
            Url(),
            Env(("https_proxy", "http://127.0.0.1:9"), ("NO_PROXY", "*")),
            EnvProxyProfile.Curl);
        Assert.Equal(ProxyVerdict.Bypassed, selected.Verdict);
    }

    [Fact]
    public void DotNet_https_does_not_use_http_proxy()
    {
        var selected = EnvironmentProxySelector.Select(Url(), Env(("HTTP_PROXY", "http://127.0.0.1:1")), EnvProxyProfile.DotNet);
        Assert.Equal(ProxyVerdict.Direct, selected.Verdict);
    }

    [Fact]
    public void DotNet_leading_dot_bypass()
    {
        var selected = EnvironmentProxySelector.Select(
            Url(),
            Env(("HTTPS_PROXY", "http://127.0.0.1:9"), ("NO_PROXY", ".example.com")),
            EnvProxyProfile.DotNet);
        Assert.Equal(ProxyVerdict.Bypassed, selected.Verdict);
    }

    [Fact]
    public void DotNet_star_does_not_bypass()
    {
        var selected = EnvironmentProxySelector.Select(
            Url(),
            Env(("HTTPS_PROXY", "http://127.0.0.1:9"), ("NO_PROXY", "*")),
            EnvProxyProfile.DotNet);
        Assert.Equal(ProxyVerdict.Proxy, selected.Verdict);
    }

    private static Uri Url() => new("https://example.com/a");
}

public class ConfigParserTests
{
    [Fact]
    public void Npmrc_skips_comments_and_keeps_last_value()
    {
        var settings = NpmrcParser.Parse("""
            ; comment
            # comment
            proxy=http://127.0.0.1:1
            https-proxy = "http://127.0.0.1:2"
            proxy=http://127.0.0.1:3
            noproxy=localhost
            """, @"C:\Users\X\.npmrc");

        Assert.Equal("http://127.0.0.1:3", NpmrcParser.Last(settings, "proxy")!.Value);
        Assert.Equal(4, NpmrcParser.Last(settings, "https-proxy")!.Line);
        Assert.Equal(@"C:\Users\X\.npmrc", NpmrcParser.Last(settings, "noproxy")!.FilePath);
    }

    [Fact]
    public void Gitconfig_reads_url_section_and_line()
    {
        var entries = GitConfigParser.ParseFile("""
            [http]
                proxy = http://127.0.0.1:7890
            [http "https://example.com"]
                proxy =
            [https]
                proxy = http://ignored
            """, @"C:\Users\X\.gitconfig", "global");

        Assert.Equal("http.proxy", entries[0].Key);
        Assert.Equal(2, entries[0].Line);
        Assert.Equal("http.https://example.com.proxy", entries[1].Key);
        Assert.Equal("", entries[1].Value);
        Assert.Equal("https.proxy", entries[2].Key);
    }

    [Fact]
    public void Git_show_origin_output_parses_tabs()
    {
        var text = "global\tfile:C:/Users/X/.gitconfig\thttp.proxy http://127.0.0.1:7890\n";
        var entries = GitConfigParser.ParseGitOutput(text);
        Assert.Single(entries);
        Assert.Equal("global", entries[0].Scope);
        Assert.Equal(@"C:\Users\X\.gitconfig", entries[0].FilePath);
        Assert.Equal("http://127.0.0.1:7890", entries[0].Value);
    }

    [Fact]
    public void Pip_ini_reads_global_proxy_line()
    {
        var settings = PipIniParser.Parse("""
            [global]
            proxy = http://127.0.0.1:7890
            """, @"C:\Users\X\AppData\Roaming\pip\pip.ini");
        Assert.Equal("proxy", settings[0].Key);
        Assert.Equal(2, settings[0].Line);
        Assert.Equal("global", settings[0].Section);
    }

    [Fact]
    public void Firefox_prefs_and_profile()
    {
        var prefs = FirefoxPrefsParser.Parse("""
            user_pref("network.proxy.type", 1);
            user_pref("network.proxy.http", "127.0.0.1");
            user_pref("network.proxy.http_port", 7890);
            """);
        Assert.Equal(1, prefs.GetInt("network.proxy.type"));
        Assert.Equal("127.0.0.1", prefs.Get("network.proxy.http"));

        var directory = FirefoxProfileLocator.FindDefaultProfileDirectory("""
            [InstallABC]
            Default=Profiles/abc.default-release
            [Profile0]
            Path=Profiles/other
            """, @"C:\Users\X\AppData\Roaming\Mozilla\Firefox\profiles.ini");
        Assert.Equal(@"C:\Users\X\AppData\Roaming\Mozilla\Firefox\Profiles\abc.default-release", directory);
    }
}

public class ProgramRuleTests
{
    private static EnvironmentCatalog Env(params (string Key, string Value)[] pairs) =>
        EnvironmentCatalog.FromProcess(pairs.ToDictionary(pair => pair.Key, pair => (string?)pair.Value));

    private static Uri Url(string url = "https://example.com/a") => new(url);

    [Fact]
    public void Git_config_overrides_environment_and_names_the_file()
    {
        var decision = GitProxyRules.Resolve(
            Url(),
            [new GitProxyEntry("http.proxy", "http://user:secret@127.0.0.1:7890", @"C:\Users\X\.gitconfig", "global", 12)],
            Env(("https_proxy", "http://10.0.0.1:1")),
            gitWasQueried: true,
            projectFolderSelected: false);

        Assert.Equal(ProxyVerdict.Proxy, decision.Verdict);
        Assert.Equal("http://***:***@127.0.0.1:7890", decision.ProxyUsed);
        Assert.Contains("line 12", decision.DecidedBy);
        Assert.Contains("Environment variables are ignored", decision.Explanation);
        Assert.Contains("git config --global --unset http.proxy", decision.Fixes[0].Command);
    }

    [Fact]
    public void Git_empty_proxy_forces_direct()
    {
        var decision = GitProxyRules.Resolve(
            Url(),
            [new GitProxyEntry("http.proxy", "", @"C:\Users\X\.gitconfig", "global", 4)],
            Env(("https_proxy", "http://127.0.0.1:9")),
            true,
            true);
        Assert.Equal(ProxyVerdict.Direct, decision.Verdict);
        Assert.Contains("empty", decision.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Git_url_specific_proxy_wins_over_general()
    {
        var decision = GitProxyRules.Resolve(
            Url("https://example.com/foo"),
            [
                new GitProxyEntry("http.proxy", "http://127.0.0.1:1", @"C:\gitconfig", "global", 1),
                new GitProxyEntry("http.https://example.com.proxy", "http://127.0.0.1:2", @"C:\gitconfig", "global", 4)
            ],
            Env(),
            true,
            true);
        Assert.Equal(2, decision.Endpoint!.Port);
    }

    [Fact]
    public void Npm_https_proxy_in_user_file_beats_environment()
    {
        var settings = NpmrcParser.Parse("https-proxy=http://127.0.0.1:7890\nnoproxy=localhost\n", @"C:\Users\X\.npmrc");
        var decision = NpmProxyRules.Resolve(Url(), [("user", settings)], Env(("HTTPS_PROXY", "http://10.0.0.1:1")), false);
        Assert.Equal(7890, decision.Endpoint!.Port);
        Assert.Contains(".npmrc", decision.DecidedBy);
        Assert.Contains("npm config delete https-proxy", decision.Fixes[0].Command);
    }

    [Fact]
    public void Npm_falls_back_to_environment()
    {
        var decision = NpmProxyRules.Resolve(Url(), [], Env(("https_proxy", "http://127.0.0.1:9")), false);
        Assert.Equal(ProxyVerdict.Proxy, decision.Verdict);
        Assert.Equal(9, decision.Endpoint!.Port);
    }

    [Fact]
    public void Pip_proxy_env_beats_ini()
    {
        var ini = PipIniParser.Parse("[global]\nproxy = http://127.0.0.1:1\n", @"C:\Users\X\AppData\Roaming\pip\pip.ini");
        var decision = PipProxyRules.Resolve(Url(), ini, Env(("PIP_PROXY", "http://127.0.0.1:9")));
        Assert.Equal(9, decision.Endpoint!.Port);
        Assert.Contains("PIP_PROXY", decision.DecidedBy);
    }

    [Fact]
    public void Pip_ini_used_when_env_specific_is_absent()
    {
        var ini = PipIniParser.Parse("[global]\nproxy = http://127.0.0.1:7890\n", @"C:\ProgramData\pip\pip.ini");
        var decision = PipProxyRules.Resolve(Url(), ini, Env(("HTTPS_PROXY", "http://10.0.0.1:1")));
        Assert.Equal(7890, decision.Endpoint!.Port);
        Assert.Contains("pip.ini", decision.Explanation);
        Assert.True(decision.Fixes[0].NeedsAdmin);
    }

    [Fact]
    public void Curl_config_overrides_environment()
    {
        var rc = new CurlRcSettings("http://127.0.0.1:7890", 3, null, null, @"C:\Users\X\AppData\Roaming\_curlrc");
        var decision = CurlProxyRules.Resolve(Url(), rc, Env(("https_proxy", "http://10.0.0.1:1")));
        Assert.Equal(7890, decision.Endpoint!.Port);
        Assert.Contains("line 3", decision.DecidedBy);
        Assert.Contains("ignored", decision.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Firefox_manual_share_and_system()
    {
        var manual = FirefoxPrefsParser.Parse("""
            user_pref("network.proxy.type", 1);
            user_pref("network.proxy.share_proxy_settings", true);
            user_pref("network.proxy.http", "127.0.0.1");
            user_pref("network.proxy.http_port", 7890);
            user_pref("network.proxy.no_proxies_on", "localhost, 127.0.0.1");
            """);
        var decision = FirefoxProxyRules.Resolve(Url(), manual, @"C:\prefs.js").Decision;
        Assert.Equal(7890, decision!.Endpoint!.Port);

        var bypass = FirefoxProxyRules.Resolve(new Uri("http://localhost"), manual, @"C:\prefs.js").Decision;
        Assert.Equal(ProxyVerdict.Bypassed, bypass!.Verdict);

        var system = FirefoxProxyRules.Resolve(Url(), FirefoxPrefsParser.Parse(""), @"C:\prefs.js");
        Assert.Equal(FirefoxMode.System, system.Mode);

        var direct = FirefoxProxyRules.Resolve(Url(), FirefoxPrefsParser.Parse("user_pref(\"network.proxy.type\", 0);"), @"C:\prefs.js");
        Assert.Equal(ProxyVerdict.Direct, direct.Decision!.Verdict);
    }

    [Fact]
    public void WinInet_manual_proxy_and_bypass()
    {
        var settings = new WinInetSettings
        {
            ProxyEnable = true,
            ProxyServer = "127.0.0.1:7890",
            ProxyOverride = "<local>;example.com"
        };
        var via = WinInetRules.Resolve(Url("https://github.com"), settings, null, "chromium", "Chrome / Edge", "");
        Assert.Equal(ProxyVerdict.Proxy, via.Verdict);
        Assert.Equal(7890, via.Endpoint!.Port);

        var bypassed = WinInetRules.Resolve(Url(), settings, null, "chromium", "Chrome / Edge", "");
        Assert.Equal(ProxyVerdict.Bypassed, bypassed.Verdict);
    }
}

public class DotNetResolverTests
{
    [Fact]
    public async Task Http_proxy_does_not_send_https_through_WinInet()
    {
        var resolver = new DotNetHttpClientProxyResolver(() => new DirectProxy());
        var request = new ResolutionRequest(
            new Uri("https://example.com"),
            null,
            new WinInetSettings { ProxyEnable = true, ProxyServer = "127.0.0.1:8888" },
            WinHttpSettings.Empty,
            EnvironmentCatalog.FromProcess(new Dictionary<string, string?> { ["HTTP_PROXY"] = "http://127.0.0.1:7890" }));

        var decision = await resolver.ResolveAsync(request, CancellationToken.None);
        Assert.Equal(ProxyVerdict.Direct, decision.Verdict);
        Assert.Contains("HTTP_PROXY", decision.Explanation, StringComparison.Ordinal);
        Assert.Contains("ignores WinINET", decision.Explanation, StringComparison.Ordinal);
    }

    private sealed class DirectProxy : System.Net.IWebProxy
    {
        public System.Net.ICredentials? Credentials { get; set; }
        public Uri? GetProxy(Uri destination) => destination;
        public bool IsBypassed(Uri host) => true;
    }
}

public class ConflictDetectorTests
{
    [Fact]
    public void Mixed_proxy_and_direct_is_described()
    {
        var decisions = new[]
        {
            Row("chromium", "Chrome / Edge", ProxyVerdict.Proxy, "127.0.0.1", 7890),
            Row("curl", "curl.exe", ProxyVerdict.Direct, null, 0),
            Row("git", "git", ProxyVerdict.Direct, null, 0)
        };
        var conflicts = ConflictDetector.Detect(decisions, [], []);
        Assert.Contains(conflicts, conflict => conflict.Message == "Chrome / Edge uses 127.0.0.1:7890 but curl.exe and git go DIRECT.");
    }

    [Fact]
    public void Dead_loopback_proxy_and_env_are_flagged()
    {
        var env = new EnvironmentVariableSetting("HTTPS_PROXY", EnvironmentScope.Process, true, "http://127.0.0.1:7899", "http://127.0.0.1:7899", "Process");
        var probe = new ProbeResult("127.0.0.1", 7899, false, true, null, null, "timeout");
        var conflicts = ConflictDetector.Detect([], [probe], [env]);
        Assert.Contains(conflicts, conflict => conflict.Message.Contains("nothing is listening", StringComparison.Ordinal) && conflict.Message.Contains("HTTPS_PROXY", StringComparison.Ordinal));
    }

    [Fact]
    public void Same_proxy_is_not_a_conflict()
    {
        var decisions = new[]
        {
            Row("chromium", "Chrome / Edge", ProxyVerdict.Proxy, "127.0.0.1", 7890),
            Row("git", "git", ProxyVerdict.Proxy, "127.0.0.1", 7890)
        };
        Assert.DoesNotContain(ConflictDetector.Detect(decisions, [], []), conflict => conflict.Message.Contains("uses", StringComparison.Ordinal));
    }

    [Fact]
    public void User_variable_missing_from_process_is_a_conflict()
    {
        var user = new EnvironmentVariableSetting("HTTPS_PROXY", EnvironmentScope.User, true, "masked", "http://127.0.0.1:7890", @"HKCU\Environment");
        var conflicts = ConflictDetector.Detect([], [], [user]);
        Assert.Contains(conflicts, conflict => conflict.Message.Contains("this process does not have it", StringComparison.Ordinal));
        Assert.Contains(conflicts.SelectMany(conflict => conflict.Fixes), fix => fix.Command.Contains("setx HTTPS_PROXY", StringComparison.Ordinal));
    }

    private static ProxyDecision Row(string id, string program, ProxyVerdict verdict, string? host, int port)
    {
        ProxyEndpoint? endpoint = host == null ? null : new ProxyEndpoint { Scheme = "http", Host = host, Port = port };
        return ProxyDecisions.Make(id, program, verdict, endpoint, "test", "", "because");
    }
}

public class ReportFormatterTests
{
    [Fact]
    public void Report_masks_credentials_by_default_path()
    {
        var endpoint = new ProxyEndpoint { Scheme = "http", Host = "127.0.0.1", Port = 7890, Username = "user", Password = "secret" };
        var decision = ProxyDecisions.Make("git", "git", ProxyVerdict.Proxy, endpoint, "http.proxy", "", "uses it");
        var report = new ProxyReport(
            DateTimeOffset.Parse("2026-12-03T21:00:00+01:00"),
            "https://example.com",
            null,
            new ProxyLayersSnapshot(
                new WinInetSettings { ProxyServer = "http://user:secret@127.0.0.1:7890", ProxyEnable = true },
                WinHttpSettings.Empty,
                [new EnvironmentVariableSetting("HTTPS_PROXY", EnvironmentScope.User, true, "masked", "http://user:secret@10.0.0.1:8080", @"HKCU\Environment")]),
            [decision],
            [],
            []);

        var masked = ReportFormatter.ToMarkdown(report, maskCredentials: true);
        Assert.DoesNotContain("secret", masked, StringComparison.Ordinal);
        Assert.Contains("***:***", masked, StringComparison.Ordinal);

        var raw = ReportFormatter.ToJson(report, maskCredentials: false);
        Assert.Contains("secret", raw, StringComparison.Ordinal);
    }
}
