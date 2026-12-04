namespace ProxyWhy.Core;

public abstract class ProxyResolverBase : IProxyResolver
{
    private readonly IAppLogger _logger;

    protected ProxyResolverBase(IAppLogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
    }

    public abstract string ProgramId { get; }
    public abstract string DisplayName { get; }

    public async Task<ProxyDecision> ResolveAsync(ResolutionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await Task.Run(() => ResolveCore(request), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error($"{DisplayName} could not be checked.", ex);
            return ProxyDecisions.Unknown(ProgramId, DisplayName, ex.Message);
        }
    }

    protected abstract ProxyDecision ResolveCore(ResolutionRequest request);
}

public sealed class ChromiumProxyResolver : ProxyResolverBase
{
    private readonly IPacEvaluator _pac;

    public ChromiumProxyResolver(IPacEvaluator pac, IAppLogger? logger = null) : base(logger) => _pac = pac;

    public override string ProgramId => "chromium";
    public override string DisplayName => "Chrome / Edge";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        const string note = "A shortcut or command line can override this with --proxy-server, --proxy-pac-url, --proxy-bypass-list, or --no-proxy-server. Those flags are not read here.";
        var pac = Evaluate(request);
        return WinInetRules.Resolve(request.Url, request.WinInet, pac, ProgramId, DisplayName, note);
    }

    private PacEvaluation? Evaluate(ResolutionRequest request)
    {
        if (!request.WinInet.AutoDetect && string.IsNullOrWhiteSpace(request.WinInet.AutoConfigUrl))
            return null;
        return _pac.Evaluate(request.Url, request.WinInet.AutoDetect, request.WinInet.AutoConfigUrl);
    }
}

public sealed class FirefoxProxyResolver : ProxyResolverBase
{
    private readonly IFileSystem _files;
    private readonly IPacEvaluator _pac;
    private readonly string _profilesIni;

    public FirefoxProxyResolver(IFileSystem files, IPacEvaluator pac, string? profilesIniPath = null, IAppLogger? logger = null)
        : base(logger)
    {
        _files = files;
        _pac = pac;
        _profilesIni = profilesIniPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Mozilla", "Firefox", "profiles.ini");
    }

    public override string ProgramId => "firefox";
    public override string DisplayName => "Firefox";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        if (!_files.FileExists(_profilesIni))
        {
            return ProxyDecisions.Make(ProgramId, DisplayName, ProxyVerdict.Unknown, null, _profilesIni, "",
                "Firefox does not appear to be set up for this user. profiles.ini was not found, so its proxy choice is unknown.");
        }

        var profileDir = FirefoxProfileLocator.FindDefaultProfileDirectory(_files.ReadAllText(_profilesIni), _profilesIni);
        if (string.IsNullOrWhiteSpace(profileDir))
            return ProxyDecisions.Unknown(ProgramId, DisplayName, "Firefox profiles.ini has no default profile.");

        var prefsPath = Path.Combine(profileDir, "prefs.js");
        if (!_files.FileExists(prefsPath))
            return ProxyDecisions.Unknown(ProgramId, DisplayName, $"The default profile has no prefs.js ({prefsPath}).");

        var prefs = FirefoxPrefsParser.Parse(_files.ReadAllText(prefsPath));
        var userJs = Path.Combine(profileDir, "user.js");
        if (_files.FileExists(userJs))
            prefs = FirefoxPrefsParser.Overlay(prefs, FirefoxPrefsParser.Parse(_files.ReadAllText(userJs)));

        var result = FirefoxProxyRules.Resolve(request.Url, prefs, prefsPath);
        return result.Mode switch
        {
            FirefoxMode.System => WithSystemNote(WinInetRules.Resolve(request.Url, request.WinInet, EvaluateWinInet(request), ProgramId, DisplayName, ""), prefsPath),
            FirefoxMode.Wpad => FromPac(request.Url, _pac.Evaluate(request.Url, autoDetect: true, autoConfigUrl: null), "network.proxy.type 4 (auto-detect) in " + prefsPath, prefsPath),
            FirefoxMode.Pac => FromPac(request.Url, _pac.Evaluate(request.Url, autoDetect: false, result.PacUrl), $"network.proxy.autoconfig_url in {prefsPath}", prefsPath),
            _ => result.Decision ?? ProxyDecisions.Unknown(ProgramId, DisplayName, "Firefox preferences could not be applied.")
        };
    }

    private PacEvaluation? EvaluateWinInet(ResolutionRequest request)
    {
        if (!request.WinInet.AutoDetect && string.IsNullOrWhiteSpace(request.WinInet.AutoConfigUrl))
            return null;
        return _pac.Evaluate(request.Url, request.WinInet.AutoDetect, request.WinInet.AutoConfigUrl);
    }

    private ProxyDecision WithSystemNote(ProxyDecision decision, string prefsPath)
    {
        var explanation = $"Firefox uses the system proxy because network.proxy.type is 5 or missing in {prefsPath}. {decision.Explanation}";
        return decision with { Explanation = explanation, DecidedBy = decision.DecidedBy };
    }

    private ProxyDecision FromPac(Uri url, PacEvaluation pac, string decidedBy, string prefsPath)
    {
        if (pac.Succeeded && PacListParser.TryParseFirst(pac.ProxyList, out var directive))
        {
            if (directive.Direct || directive.Endpoint == null)
            {
                return ProxyDecisions.Make(ProgramId, DisplayName, ProxyVerdict.Direct, null, decidedBy, "",
                    $"Firefox goes direct because its proxy script returned DIRECT ({pac.ProxyList}).",
                    [Fixes.FirefoxUseSystem()]);
            }

            return ProxyDecisions.Make(ProgramId, DisplayName, ProxyVerdict.Proxy, directive.Endpoint, decidedBy,
                $"PAC result: {pac.ProxyList}",
                $"Firefox uses {directive.Endpoint.ToDisplayString()} because its proxy script returned \"{pac.ProxyList}\".",
                [Fixes.FirefoxUseSystem()]);
        }

        var reason = pac.WpadFoundNothing
            ? "WPAD auto-detect is on, but no proxy configuration was found."
            : $"The Firefox proxy script could not be evaluated: {pac.Error}";
        return ProxyDecisions.Make(ProgramId, DisplayName, ProxyVerdict.Direct, null, decidedBy, reason,
            $"Firefox goes direct. {reason} Settings are in {prefsPath}.",
            [Fixes.FirefoxUseSystem()]);
    }
}

public sealed class CurlProxyResolver : ProxyResolverBase
{
    private readonly IFileSystem _files;

    public CurlProxyResolver(IFileSystem files, IAppLogger? logger = null) : base(logger) => _files = files;

    public override string ProgramId => "curl";
    public override string DisplayName => "curl.exe";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        CurlRcSettings? found = null;
        foreach (var path in CurlRcCandidates())
        {
            if (!_files.FileExists(path))
                continue;
            // curl reads the first config file it finds and does not continue to the next location.
            found = CurlRcParser.Parse(_files.ReadAllText(path), path);
            break;
        }

        return CurlProxyRules.Resolve(request.Url, found, request.Environment);
    }

    public static IEnumerable<string> CurlRcCandidates()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var curlHome = Environment.GetEnvironmentVariable("CURL_HOME");
        if (!string.IsNullOrWhiteSpace(curlHome))
        {
            yield return Path.Combine(curlHome, "_curlrc");
            yield return Path.Combine(curlHome, ".curlrc");
        }

        if (!string.IsNullOrWhiteSpace(appData))
        {
            yield return Path.Combine(appData, "_curlrc");
            yield return Path.Combine(appData, ".curlrc");
        }

        if (!string.IsNullOrWhiteSpace(profile))
        {
            yield return Path.Combine(profile, "_curlrc");
            yield return Path.Combine(profile, ".curlrc");
        }
    }
}

public sealed class GitProxyResolver : ProxyResolverBase
{
    private readonly IProcessRunner _processes;
    private readonly IFileSystem _files;

    public GitProxyResolver(IProcessRunner processes, IFileSystem files, IAppLogger? logger = null) : base(logger)
    {
        _processes = processes;
        _files = files;
    }

    public override string ProgramId => "git";
    public override string DisplayName => "git";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.ProjectDirectory))
        {
            args.Add("-C");
            args.Add(request.ProjectDirectory);
        }

        args.Add("config");
        args.Add("--show-origin");
        args.Add("--show-scope");
        args.Add("--get-regexp");
        args.Add("proxy");

        var ran = _processes.Run("git", args, request.ProjectDirectory, 4000);
        if (ran.Started && !ran.TimedOut)
        {
            var entries = GitConfigParser.ParseGitOutput(ran.StandardOutput)
                .Select(entry => WithLine(entry))
                .ToList();
            return GitProxyRules.Resolve(request.Url, entries, request.Environment, gitWasQueried: true, request.ProjectDirectory != null);
        }

        var fallback = new List<GitProxyEntry>();
        foreach (var (path, scope) in FallbackFiles(request.ProjectDirectory))
        {
            if (!_files.FileExists(path))
                continue;
            fallback.AddRange(GitConfigParser.ParseFile(_files.ReadAllText(path), path, scope));
        }

        return GitProxyRules.Resolve(request.Url, fallback, request.Environment, gitWasQueried: false, request.ProjectDirectory != null);
    }

    private GitProxyEntry WithLine(GitProxyEntry entry)
    {
        if (entry.Line != null || string.IsNullOrWhiteSpace(entry.FilePath) || !_files.FileExists(entry.FilePath))
            return entry;
        var line = GitConfigParser.FindLine(_files.ReadAllText(entry.FilePath), entry.Key);
        return entry with { Line = line };
    }

    private static IEnumerable<(string Path, string Scope)> FallbackFiles(string? projectDirectory)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            yield return (Path.Combine(profile, ".gitconfig"), "global");
            yield return (Path.Combine(profile, ".config", "git", "config"), "global");
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
            yield return (Path.Combine(programFiles, "Git", "etc", "gitconfig"), "system");

        if (!string.IsNullOrWhiteSpace(projectDirectory))
            yield return (Path.Combine(projectDirectory, ".git", "config"), "local");
    }
}

public sealed class NpmProxyResolver : ProxyResolverBase
{
    private readonly IFileSystem _files;
    private readonly IProcessRunner _processes;

    public NpmProxyResolver(IFileSystem files, IProcessRunner processes, IAppLogger? logger = null) : base(logger)
    {
        _files = files;
        _processes = processes;
    }

    public override string ProgramId => "npm";
    public override string DisplayName => "npm";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        var files = new List<(string Label, IReadOnlyList<NpmSetting> Settings)>();
        if (!string.IsNullOrWhiteSpace(request.ProjectDirectory))
            Add(files, "project", Path.Combine(request.ProjectDirectory, ".npmrc"));

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
            Add(files, "user", Path.Combine(profile, ".npmrc"));

        var global = GlobalConfigPath();
        if (!string.IsNullOrWhiteSpace(global))
            Add(files, "global", global);

        return NpmProxyRules.Resolve(request.Url, files, request.Environment, request.ProjectDirectory != null);
    }

    private void Add(List<(string Label, IReadOnlyList<NpmSetting> Settings)> files, string label, string path)
    {
        if (!_files.FileExists(path))
            return;
        files.Add((label, NpmrcParser.Parse(_files.ReadAllText(path), path)));
    }

    private string GlobalConfigPath()
    {
        var ran = _processes.Run("npm", ["config", "get", "globalconfig"], null, 3000);
        if (ran.Started && ran.ExitCode == 0)
        {
            var path = ran.StandardOutput.Trim().Trim('"');
            if (path.Length > 0 && !path.Equals("undefined", StringComparison.OrdinalIgnoreCase) && _files.FileExists(path))
                return path;
            if (path.Length > 0 && !path.Equals("undefined", StringComparison.OrdinalIgnoreCase))
                return path;
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(appData) ? "" : Path.Combine(appData, "npm", "etc", "npmrc");
    }
}

public sealed class PipProxyResolver : ProxyResolverBase
{
    private readonly IFileSystem _files;

    public PipProxyResolver(IFileSystem files, IAppLogger? logger = null) : base(logger) => _files = files;

    public override string ProgramId => "pip";
    public override string DisplayName => "pip";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        var settings = new List<PipSetting>();
        if (!string.IsNullOrWhiteSpace(request.ProjectDirectory))
            Add(settings, Path.Combine(request.ProjectDirectory, "pip.ini"));

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
            Add(settings, Path.Combine(appData, "pip", "pip.ini"));

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData))
            Add(settings, Path.Combine(programData, "pip", "pip.ini"));

        return PipProxyRules.Resolve(request.Url, settings, request.Environment);
    }

    private void Add(List<PipSetting> settings, string path)
    {
        if (_files.FileExists(path))
            settings.AddRange(PipIniParser.Parse(_files.ReadAllText(path), path));
    }
}

public sealed class WindowsPowerShellProxyResolver : ProxyResolverBase
{
    private readonly IPacEvaluator _pac;

    public WindowsPowerShellProxyResolver(IPacEvaluator pac, IAppLogger? logger = null) : base(logger) => _pac = pac;

    public override string ProgramId => "powershell";
    public override string DisplayName => "Windows PowerShell 5.1";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        const string note = "Windows PowerShell 5.1 uses the WinINET proxy. It ignores HTTP_PROXY, HTTPS_PROXY, and ALL_PROXY.";
        PacEvaluation? pac = null;
        if (request.WinInet.AutoDetect || !string.IsNullOrWhiteSpace(request.WinInet.AutoConfigUrl))
            pac = _pac.Evaluate(request.Url, request.WinInet.AutoDetect, request.WinInet.AutoConfigUrl);
        return WinInetRules.Resolve(request.Url, request.WinInet, pac, ProgramId, DisplayName, note);
    }
}

public sealed class WinHttpServiceProxyResolver : ProxyResolverBase
{
    private readonly IPacEvaluator _pac;

    public WinHttpServiceProxyResolver(IPacEvaluator pac, IAppLogger? logger = null) : base(logger) => _pac = pac;

    public override string ProgramId => "winhttp";
    public override string DisplayName => "WinHTTP services";

    protected override ProxyDecision ResolveCore(ResolutionRequest request)
    {
        PacEvaluation? pac = null;
        if (request.WinHttp.Access == WinHttpAccess.Automatic)
            pac = _pac.Evaluate(request.Url, autoDetect: true, autoConfigUrl: null);
        return WinHttpRules.Resolve(request.Url, request.WinHttp, pac);
    }
}
