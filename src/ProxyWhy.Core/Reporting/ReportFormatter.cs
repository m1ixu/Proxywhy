using System.Text;
using System.Text.Json;

namespace ProxyWhy.Core;

public static class ReportFormatter
{
    public static string ToMarkdown(ProxyReport report, bool maskCredentials)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Proxwhy report");
        builder.AppendLine();
        builder.AppendLine($"Generated: {report.GeneratedAt:O}");
        builder.AppendLine($"URL: {report.Url}");
        if (!string.IsNullOrWhiteSpace(report.ProjectDirectory))
            builder.AppendLine($"Project folder: {report.ProjectDirectory}");
        builder.AppendLine();
        builder.AppendLine("Proxwhy only reads settings. Nothing here was changed.");
        builder.AppendLine();
        builder.AppendLine("## Proxy layers");
        builder.AppendLine();
        builder.AppendLine("### WinINET (Windows Settings)");
        builder.AppendLine();
        var win = report.Layers.WinInet;
        builder.AppendLine($"- Source: {win.Source}");
        builder.AppendLine($"- ProxyEnable: {(win.ProxyEnable ? "1" : "0")}");
        builder.AppendLine($"- ProxyServer: {Show(win.ProxyServer, maskCredentials)}");
        builder.AppendLine($"- ProxyOverride: {Show(win.ProxyOverride, maskCredentials)}");
        builder.AppendLine($"- AutoConfigURL: {Show(win.AutoConfigUrl, maskCredentials)}");
        builder.AppendLine($"- AutoDetect: {(win.AutoDetect ? "on" : "off")}");
        if (!string.IsNullOrWhiteSpace(win.ReadError))
            builder.AppendLine($"- Read error: {win.ReadError}");
        builder.AppendLine();
        builder.AppendLine("### WinHTTP (machine)");
        builder.AppendLine();
        var http = report.Layers.WinHttp;
        builder.AppendLine($"- Access: {http.Access}");
        builder.AppendLine($"- Proxy: {Show(http.Proxy, maskCredentials)}");
        builder.AppendLine($"- Bypass: {Show(http.Bypass, maskCredentials)}");
        if (!string.IsNullOrWhiteSpace(http.ReadError))
            builder.AppendLine($"- Read error: {http.ReadError}");
        builder.AppendLine();
        builder.AppendLine("### Environment variables");
        builder.AppendLine();
        builder.AppendLine("| Variable | Scope | Value | Where |");
        builder.AppendLine("| --- | --- | --- | --- |");
        foreach (var row in report.Layers.EnvironmentVariables)
        {
            var value = row.IsSet
                ? Cell(maskCredentials ? CredentialMasker.Mask(row.RawValue) : row.RawValue)
                : "not set";
            builder.AppendLine($"| {Cell(row.Name)} | {row.Scope} | {value} | {Cell(row.Location)} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Verdicts");
        builder.AppendLine();
        builder.AppendLine("| Program | Verdict | Proxy used | Decided by | Notes |");
        builder.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var decision in report.Decisions)
        {
            var proxy = decision.ProxyUsed;
            if (!maskCredentials && decision.Endpoint != null)
                proxy = decision.Endpoint.ToRawString();
            builder.AppendLine($"| {Cell(decision.Program)} | {decision.Verdict} | {Cell(proxy)} | {Cell(decision.DecidedBy)} | {Cell(decision.Notes)} |");
        }

        builder.AppendLine();
        builder.AppendLine("### Why");
        builder.AppendLine();
        foreach (var decision in report.Decisions)
        {
            builder.AppendLine($"#### {decision.Program}");
            builder.AppendLine();
            builder.AppendLine(decision.Explanation);
            builder.AppendLine();
        }

        builder.AppendLine("## Conflicts");
        builder.AppendLine();
        if (report.Conflicts.Count == 0)
            builder.AppendLine("None.");
        else
        {
            foreach (var conflict in report.Conflicts)
            {
                builder.AppendLine($"- {conflict.Message}");
                foreach (var fix in conflict.Fixes)
                {
                    var admin = fix.NeedsAdmin ? " (needs admin)" : "";
                    builder.AppendLine($"  - `{fix.Command}`{admin} — {fix.Description}");
                }
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Proxy reachability");
        builder.AppendLine();
        if (report.Probes.Count == 0)
            builder.AppendLine("No proxy endpoints to test.");
        else
        {
            foreach (var probe in report.Probes)
            {
                var state = probe.Reachable ? "reachable" : "unreachable";
                var process = probe.ListenerProcess == null ? "" : $", listener {probe.ListenerProcess}";
                if (probe.ListenerPid != null && probe.ListenerProcess == null)
                    process = $", listener pid {probe.ListenerPid}";
                builder.AppendLine($"- {probe.Host}:{probe.Port} {state}{process}");
            }
        }

        return builder.ToString();
    }

    public static string ToJson(ProxyReport report, bool maskCredentials)
    {
        var payload = new
        {
            generatedAt = report.GeneratedAt,
            url = report.Url,
            projectDirectory = report.ProjectDirectory,
            readOnly = true,
            winInet = new
            {
                proxyEnable = report.Layers.WinInet.ProxyEnable,
                proxyServer = Show(report.Layers.WinInet.ProxyServer, maskCredentials),
                proxyOverride = Show(report.Layers.WinInet.ProxyOverride, maskCredentials),
                autoConfigUrl = Show(report.Layers.WinInet.AutoConfigUrl, maskCredentials),
                autoDetect = report.Layers.WinInet.AutoDetect,
                source = report.Layers.WinInet.Source,
                readError = report.Layers.WinInet.ReadError
            },
            winHttp = new
            {
                access = report.Layers.WinHttp.Access.ToString(),
                proxy = Show(report.Layers.WinHttp.Proxy, maskCredentials),
                bypass = Show(report.Layers.WinHttp.Bypass, maskCredentials),
                readError = report.Layers.WinHttp.ReadError
            },
            environment = report.Layers.EnvironmentVariables.Select(row => new
            {
                name = row.Name,
                scope = row.Scope.ToString(),
                value = row.IsSet ? (maskCredentials ? CredentialMasker.Mask(row.RawValue) : row.RawValue) : "not set",
                location = row.Location
            }),
            verdicts = report.Decisions.Select(decision => new
            {
                program = decision.Program,
                verdict = decision.Verdict.ToString(),
                proxyUsed = !maskCredentials && decision.Endpoint != null ? decision.Endpoint.ToRawString() : decision.ProxyUsed,
                decidedBy = decision.DecidedBy,
                notes = decision.Notes,
                explanation = decision.Explanation
            }),
            conflicts = report.Conflicts.Select(conflict => new
            {
                message = conflict.Message,
                fixes = conflict.Fixes.Select(fix => new { command = fix.Command, needsAdmin = fix.NeedsAdmin, description = fix.Description })
            }),
            reachability = report.Probes.Select(probe => new
            {
                host = probe.Host,
                port = probe.Port,
                reachable = probe.Reachable,
                listenerProcess = probe.ListenerProcess,
                listenerPid = probe.ListenerPid,
                error = probe.Error
            })
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    private static string Show(string? value, bool maskCredentials)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "not set";
        return maskCredentials ? CredentialMasker.Mask(value) : value;
    }

    private static string Cell(string? value)
    {
        var text = string.IsNullOrWhiteSpace(value) ? "—" : value.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        return text.Replace("|", "\\|", StringComparison.Ordinal);
    }
}
