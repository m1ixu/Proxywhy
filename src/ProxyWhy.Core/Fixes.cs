namespace ProxyWhy.Core;

public static class Fixes
{
    public static FixSuggestion ClearUserVariable(string name) => new(
        $"[Environment]::SetEnvironmentVariable('{name}',$null,'User')",
        $"Deletes the user {name} variable. setx cannot delete a variable. Open a new terminal afterwards.",
        false);

    public static FixSuggestion SetxEmpty(string name) => new(
        $"setx {name} \"\"",
        "setx writes an empty string, which still counts as set. Prefer the PowerShell command that deletes the variable, then open a new terminal.",
        false);

    public static FixSuggestion ClearMachineVariable(string name) => new(
        $"[Environment]::SetEnvironmentVariable('{name}',$null,'Machine')",
        $"Deletes the machine {name} variable.",
        true);

    public static IReadOnlyList<FixSuggestion> ForVariable(string name, EnvironmentCatalog environment)
    {
        var fixes = new List<FixSuggestion>();
        if (environment.Get(name, EnvironmentScope.User) != null)
        {
            fixes.Add(ClearUserVariable(name));
            fixes.Add(SetxEmpty(name));
        }

        if (environment.Get(name, EnvironmentScope.Machine) != null)
            fixes.Add(ClearMachineVariable(name));

        if (fixes.Count == 0 && environment.Get(name, EnvironmentScope.Process) != null)
        {
            fixes.Add(new FixSuggestion(
                $"Remove-Item Env:{name}",
                $"{name} is only in this process. This clears it here. A program started from the Start menu never saw it.",
                false));
        }

        return fixes;
    }

    public static FixSuggestion WinHttpImport() => new(
        "netsh winhttp import proxy source=ie",
        "Copies the current user WinINET proxy into the WinHTTP machine proxy. Windows Update and many services use that proxy.",
        true);

    public static FixSuggestion WinHttpReset() => new(
        "netsh winhttp reset proxy",
        "Clears the WinHTTP machine proxy so those services connect directly.",
        true);

    public static FixSuggestion GitUnset(string? scope, string key)
    {
        var normalized = string.IsNullOrWhiteSpace(scope) ? "global" : scope.Trim().ToLowerInvariant();
        var needsAdmin = normalized == "system";
        var command = normalized switch
        {
            "system" => $"git config --system --unset {key}",
            "local" => $"git config --unset {key}",
            _ => $"git config --global --unset {key}"
        };
        var where = normalized switch
        {
            "system" => "the system git config",
            "local" => "this repository's git config",
            _ => "the global git config"
        };
        return new FixSuggestion(command, $"Removes {key} from {where}.", needsAdmin);
    }

    public static FixSuggestion NpmDelete(string key, bool global) => new(
        global ? $"npm config --location=global delete {key}" : $"npm config delete {key}",
        global
            ? $"Removes {key} from the global .npmrc."
            : $"Removes {key} from the user .npmrc.",
        false);

    public static FixSuggestion PipUnset(bool site) => new(
        site ? "pip config --site unset global.proxy" : "pip config unset global.proxy",
        site
            ? "Removes proxy from the machine pip.ini."
            : "Removes proxy from the user pip.ini.",
        site);

    public static FixSuggestion OpenProxySettings() => new(
        "start ms-settings:network-proxy",
        "Opens Windows proxy settings. Proxwhy will not change them.",
        false);

    public static FixSuggestion FirefoxUseSystem() => new(
        "Firefox: Settings, General, Network Settings, Use system proxy settings",
        "Sets network.proxy.type to 5 so Firefox follows WinINET. Proxwhy does not edit prefs.js.",
        false);
}
