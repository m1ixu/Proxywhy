using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProxyWhy.Core;

namespace ProxyWhy;

public partial class MainViewModel : ObservableObject
{
    private readonly ProxyLayerService _layers;
    private readonly ProxyCheckService _check;
    private readonly IUserDialogs _dialogs;
    private readonly IAppLogger _logger;
    private ProxyLayersSnapshot? _snapshot;
    private EnvironmentCatalog? _environment;
    private Uri? _lastUrl;

    public MainViewModel(ProxyLayerService layers, ProxyCheckService check, IUserDialogs dialogs, IAppLogger logger)
    {
        _layers = layers;
        _check = check;
        _dialogs = dialogs;
        _logger = logger;
        MaskCredentials = true;
        Status = "Reading proxy settings…";
        ConflictEmptyText = "Check a URL to compare programs.";
        ReachabilityEmptyText = "No proxies to test yet.";
        ShowVerdictEmpty = true;
        ShowConflictEmpty = true;
        ShowReachabilityEmpty = true;
        _ = RefreshLayersAsync();
    }

    [ObservableProperty] private string url = "";
    [ObservableProperty] private string projectDirectory = "";
    [ObservableProperty] private string status = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool maskCredentials = true;
    [ObservableProperty] private int selectedTab;
    [ObservableProperty] private string winInetSource = "";
    [ObservableProperty] private string winHttpSource = "";
    [ObservableProperty] private string conflictEmptyText = "";
    [ObservableProperty] private string reachabilityEmptyText = "";
    [ObservableProperty] private bool showVerdictEmpty = true;
    [ObservableProperty] private bool showConflictEmpty = true;
    [ObservableProperty] private bool showReachabilityEmpty = true;
    [ObservableProperty] private bool hasConflicts;
    [ObservableProperty] private bool hasReachability;
    [ObservableProperty] private bool hasChecked;

    public bool HasFolder => !string.IsNullOrWhiteSpace(ProjectDirectory);

    partial void OnProjectDirectoryChanged(string value) => OnPropertyChanged(nameof(HasFolder));

    public ObservableCollection<FieldViewModel> WinInetFields { get; } = [];
    public ObservableCollection<FieldViewModel> WinHttpFields { get; } = [];
    public ObservableCollection<EnvironmentRowViewModel> EnvironmentRows { get; } = [];
    public ObservableCollection<DecisionRowViewModel> Decisions { get; } = [];
    public ObservableCollection<ConflictViewModel> Conflicts { get; } = [];
    public ObservableCollection<ReachabilityRowViewModel> Reachability { get; } = [];

    private bool IsIdle => !IsBusy;

    partial void OnIsBusyChanged(bool value)
    {
        CheckCommand.NotifyCanExecuteChanged();
        RefreshLayersCommand.NotifyCanExecuteChanged();
        ViewPacCommand.NotifyCanExecuteChanged();
        CopyReportCommand.NotifyCanExecuteChanged();
        SaveReportCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task RefreshLayersAsync()
    {
        IsBusy = true;
        Status = "Reading proxy settings…";
        try
        {
            var (snapshot, environment) = await Task.Run(() => _layers.Read()).ConfigureAwait(true);
            _snapshot = snapshot;
            _environment = environment;
            ShowLayers(snapshot);
            Status = "Proxy layers loaded. Paste a URL and click Check.";
            _logger.Info("Loaded proxy layers.");
        }
        catch (Exception ex)
        {
            _logger.Error("Could not read proxy layers.", ex);
            Status = "Could not read proxy settings: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task CheckAsync()
    {
        Uri uri;
        try
        {
            uri = UrlNormalizer.Normalize(Url);
        }
        catch (FormatException ex)
        {
            Status = ex.Message;
            return;
        }

        IsBusy = true;
        Status = "Checking " + uri.AbsoluteUri + "…";
        try
        {
            var (snapshot, environment) = await Task.Run(() => _layers.Read()).ConfigureAwait(true);
            _snapshot = snapshot;
            _environment = environment;
            _lastUrl = uri;
            ShowLayers(snapshot);

            var folder = string.IsNullOrWhiteSpace(ProjectDirectory) ? null : ProjectDirectory.Trim();
            var request = new ResolutionRequest(uri, folder, snapshot.WinInet, snapshot.WinHttp, environment);
            var result = await _check.CheckAsync(request, snapshot, CancellationToken.None).ConfigureAwait(true);
            ShowResult(result);
            SelectedTab = 1;
            var conflictCount = result.Conflicts.Count;
            Status = conflictCount == 0
                ? "Checked " + uri.Host + ". No conflicts."
                : $"Checked {uri.Host}. {conflictCount} conflict{(conflictCount == 1 ? "" : "s")}.";
            _logger.Info("Checked " + uri.Scheme + "://" + uri.Host);
        }
        catch (Exception ex)
        {
            _logger.Error("Check failed.", ex);
            Status = "Check failed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Browse()
    {
        var folder = _dialogs.PickFolder();
        if (!string.IsNullOrWhiteSpace(folder))
            ProjectDirectory = folder;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ViewPacAsync()
    {
        if (_snapshot == null)
        {
            Status = "Proxy settings are not loaded yet.";
            return;
        }

        var pacUrl = _snapshot.WinInet.AutoConfigUrl;
        if (string.IsNullOrWhiteSpace(pacUrl))
        {
            var message = _snapshot.WinInet.AutoDetect
                ? "WPAD auto-detect is on, but there is no PAC URL to open. If Windows finds nothing, there is no script to show."
                : "No AutoConfigURL is set.";
            _dialogs.ShowText("PAC file", message);
            return;
        }

        IsBusy = true;
        Status = "Downloading PAC file…";
        try
        {
            var text = await PacScriptClient.DownloadAsync(pacUrl, CancellationToken.None).ConfigureAwait(true);
            _dialogs.ShowText("PAC file", text);
            Status = "PAC file loaded. It is shown read-only.";
        }
        catch (Exception ex)
        {
            _logger.Error("PAC download failed.", ex);
            _dialogs.ShowText("PAC file", "The PAC file could not be downloaded.\n\n" + ex.Message);
            Status = "Could not download the PAC file.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void CopyReport()
    {
        var report = BuildReport();
        if (report == null)
        {
            Status = "Nothing to copy yet.";
            return;
        }

        _dialogs.SetClipboard(ReportFormatter.ToMarkdown(report, MaskCredentials));
        Status = "Report copied.";
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void SaveReport()
    {
        var report = BuildReport();
        if (report == null)
        {
            Status = "Nothing to save yet.";
            return;
        }

        var path = _dialogs.PickSavePath();
        if (string.IsNullOrWhiteSpace(path))
            return;

        var json = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        var text = json
            ? ReportFormatter.ToJson(report, MaskCredentials)
            : ReportFormatter.ToMarkdown(report, MaskCredentials);
        File.WriteAllText(path, text);
        Status = "Saved " + path;
    }

    private ProxyReport? BuildReport()
    {
        if (_snapshot == null)
            return null;

        return new ProxyReport(
            DateTimeOffset.Now,
            _lastUrl?.AbsoluteUri ?? "",
            string.IsNullOrWhiteSpace(ProjectDirectory) ? null : ProjectDirectory.Trim(),
            _snapshot,
            Decisions.Select(row => row.Decision).ToList(),
            ReachabilityProbes,
            Conflicts.Select(conflict => new Conflict(conflict.Message, conflict.Fixes.Select(fix => fix.Suggestion).ToList())).ToList());
    }

    private List<ProbeResult> ReachabilityProbes { get; } = [];

    private void ShowLayers(ProxyLayersSnapshot snapshot)
    {
        WinInetSource = snapshot.WinInet.Source;
        WinHttpSource = snapshot.WinHttp.Source;
        WinInetFields.Clear();
        WinInetFields.Add(new FieldViewModel("ProxyEnable", snapshot.WinInet.ProxyEnable ? "1 (on)" : "0 (off)"));
        WinInetFields.Add(new FieldViewModel("ProxyServer", Display(snapshot.WinInet.ProxyServer)));
        WinInetFields.Add(new FieldViewModel("ProxyOverride", Display(snapshot.WinInet.ProxyOverride)));
        WinInetFields.Add(new FieldViewModel("AutoConfigURL", Display(snapshot.WinInet.AutoConfigUrl)));
        WinInetFields.Add(new FieldViewModel("AutoDetect", snapshot.WinInet.AutoDetect ? "on" : "off"));
        if (!string.IsNullOrWhiteSpace(snapshot.WinInet.ReadError))
            WinInetFields.Add(new FieldViewModel("Read error", snapshot.WinInet.ReadError));

        WinHttpFields.Clear();
        WinHttpFields.Add(new FieldViewModel("Access", snapshot.WinHttp.Access.ToString()));
        WinHttpFields.Add(new FieldViewModel("Proxy", Display(snapshot.WinHttp.Proxy)));
        WinHttpFields.Add(new FieldViewModel("Bypass", Display(snapshot.WinHttp.Bypass)));
        if (!string.IsNullOrWhiteSpace(snapshot.WinHttp.ReadError))
            WinHttpFields.Add(new FieldViewModel("Read error", snapshot.WinHttp.ReadError));

        EnvironmentRows.Clear();
        foreach (var row in snapshot.EnvironmentVariables)
        {
            EnvironmentRows.Add(new EnvironmentRowViewModel(
                row.Name,
                row.Scope.ToString(),
                row.IsSet ? row.DisplayValue : "not set",
                row.Location,
                row.IsSet));
        }
    }

    private void ShowResult(ProxyCheckResult result)
    {
        Decisions.Clear();
        foreach (var decision in result.Decisions)
            Decisions.Add(new DecisionRowViewModel(decision, TestRowAsync, CopyText));

        Conflicts.Clear();
        foreach (var conflict in result.Conflicts)
            Conflicts.Add(new ConflictViewModel(conflict, CopyText));
        ConflictEmptyText = result.Conflicts.Count == 0 ? "No conflicts." : "";

        Reachability.Clear();
        ReachabilityProbes.Clear();
        ReachabilityProbes.AddRange(result.Probes);
        foreach (var probe in result.Probes)
            Reachability.Add(ReachabilityRowViewModel.From(probe));

        HasChecked = true;
        ShowVerdictEmpty = Decisions.Count == 0;
        HasConflicts = result.Conflicts.Count > 0;
        ShowConflictEmpty = !HasConflicts;
        ConflictEmptyText = HasConflicts ? "" : "No conflicts.";
        HasReachability = result.Probes.Count > 0;
        ShowReachabilityEmpty = !HasReachability;
        ReachabilityEmptyText = HasReachability ? "" : "No proxy endpoints were found for this URL.";
    }

    [RelayCommand]
    private void SelectTab(string? index)
    {
        if (int.TryParse(index, out var tab))
            SelectedTab = tab;
    }

    [RelayCommand]
    private void ToggleDecision(DecisionRowViewModel? row)
    {
        if (row == null)
            return;
        var expand = !row.IsExpanded;
        foreach (var decision in Decisions)
            decision.IsExpanded = false;
        row.IsExpanded = expand;
    }

    private async Task TestRowAsync(DecisionRowViewModel row)
    {
        if (_lastUrl == null)
        {
            row.TestResult = "Check a URL first.";
            return;
        }

        row.IsTesting = true;
        row.TestResult = "Testing…";
        try
        {
            var result = await ConnectionTester.TestAsync(_lastUrl, row.Decision, CancellationToken.None).ConfigureAwait(true);
            row.TestResult = result.Connected
                ? $"HTTP {result.StatusCode} {result.ReasonPhrase} in {result.Elapsed.TotalMilliseconds:0} ms"
                : result.Error ?? "The request failed.";
        }
        catch (Exception ex)
        {
            _logger.Error("Live test failed.", ex);
            row.TestResult = ex.Message;
        }
        finally
        {
            row.IsTesting = false;
        }
    }

    private void CopyText(string text)
    {
        _dialogs.SetClipboard(text);
        Status = "Copied.";
    }

    private static string Display(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "not set" : CredentialMasker.Mask(value);

}

public sealed record FieldViewModel(string Label, string Value)
{
    public bool IsEmpty => Value == "not set";
}

public sealed record EnvironmentRowViewModel(string Name, string Scope, string Value, string Location, bool IsSet);

public sealed record ReachabilityRowViewModel(string HostPort, string Detail, bool IsReachable)
{
    public static ReachabilityRowViewModel From(ProbeResult probe)
    {
        var extra = probe.ListenerProcess != null
            ? $"listening process {probe.ListenerProcess}"
            : probe.ListenerPid != null ? $"listener pid {probe.ListenerPid}" : "";
        var state = probe.Reachable ? "reachable" : "unreachable";
        var detail = string.IsNullOrEmpty(extra) ? state : $"{state} · {extra}";
        return new ReachabilityRowViewModel($"{probe.Host}:{probe.Port}", detail, probe.Reachable);
    }
}

public partial class DecisionRowViewModel : ObservableObject
{
    private readonly Func<DecisionRowViewModel, Task> _test;

    public DecisionRowViewModel(ProxyDecision decision, Func<DecisionRowViewModel, Task> test, Action<string> copy)
    {
        Decision = decision;
        _test = test;
        Fixes = decision.Fixes.Select(fix => new FixViewModel(fix, copy)).ToList();
    }

    public ProxyDecision Decision { get; }
    public string Program => Decision.Program;
    public string Verdict => Decision.Verdict.ToString();
    public string ProxyUsed => Decision.ProxyUsed;
    public string DecidedBy => Decision.DecidedBy;
    public string Notes => Decision.Notes;
    public string Explanation => Decision.Explanation;
    public IReadOnlyList<FixViewModel> Fixes { get; }

    [ObservableProperty] private string testResult = "";
    [ObservableProperty] private bool isTesting;
    [ObservableProperty] private bool isExpanded;

    [RelayCommand(CanExecute = nameof(CanTest))]
    private Task TestConnectionAsync() => _test(this);

    private bool CanTest() => !IsTesting;

    partial void OnIsTestingChanged(bool value) => TestConnectionCommand.NotifyCanExecuteChanged();
}

public partial class ConflictViewModel : ObservableObject
{
    public ConflictViewModel(Conflict conflict, Action<string> copy)
    {
        Message = conflict.Message;
        Fixes = conflict.Fixes.Select(fix => new FixViewModel(fix, copy)).ToList();
    }

    public string Message { get; }
    public IReadOnlyList<FixViewModel> Fixes { get; }
}

public partial class FixViewModel : ObservableObject
{
    private readonly Action<string> _copy;

    public FixViewModel(FixSuggestion suggestion, Action<string> copy)
    {
        Suggestion = suggestion;
        _copy = copy;
    }

    public FixSuggestion Suggestion { get; }
    public string Command => Suggestion.Command;
    public string Description => Suggestion.Description;
    public bool NeedsAdmin => Suggestion.NeedsAdmin;

    [RelayCommand]
    private void Copy() => _copy(Command);
}
