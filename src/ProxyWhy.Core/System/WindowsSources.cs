using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace ProxyWhy.Core;

public sealed class WindowsFileSystem : IFileSystem
{
    public bool FileExists(string path)
    {
        try { return File.Exists(path); }
        catch { return false; }
    }

    public string ReadAllText(string path) => File.ReadAllText(path);
}

public sealed class WindowsProcessRunner : IProcessRunner
{
    public ProcessResult Run(string fileName, IReadOnlyList<string> arguments, string? workingDirectory, int timeoutMs)
    {
        try
        {
            var info = new System.Diagnostics.ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? Environment.CurrentDirectory : workingDirectory
            };
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);

            using var process = System.Diagnostics.Process.Start(info);
            if (process == null)
                return new ProcessResult(false, -1, "", "The process did not start.", false);

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
                return new ProcessResult(true, -1, Safe(stdout), Safe(stderr), true);
            }

            return new ProcessResult(true, process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult(), false);
        }
        catch (Exception ex)
        {
            return new ProcessResult(false, -1, "", ex.Message, false);
        }
    }

    private static string Safe(Task<string> task)
    {
        try { return task.GetAwaiter().GetResult(); }
        catch { return ""; }
    }
}

public sealed class WindowsEnvironmentReader : IEnvironmentReader
{
    public IReadOnlyDictionary<string, string?> ReadScope(EnvironmentScope scope)
    {
        try
        {
            return scope switch
            {
                EnvironmentScope.User => ReadRegistry(Registry.CurrentUser, @"Environment"),
                EnvironmentScope.Machine => ReadRegistry(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"),
                _ => ReadProcess()
            };
        }
        catch (Exception)
        {
            return new Dictionary<string, string?>();
        }
    }

    private static Dictionary<string, string?> ReadProcess()
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
                map[key] = entry.Value as string;
        }

        return map;
    }

    private static Dictionary<string, string?> ReadRegistry(RegistryKey hive, string path)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        using var key = hive.OpenSubKey(path, writable: false);
        if (key == null)
            return map;
        foreach (var name in key.GetValueNames())
        {
            var value = key.GetValue(name);
            map[name] = value switch
            {
                string text => text,
                null => null,
                _ => value.ToString()
            };
        }

        return map;
    }
}

public sealed class WindowsWinInetSource : IWinInetSettingsSource
{
    public WinInetSettings Read()
    {
        const string userPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        var registry = ReadRegistry(Registry.CurrentUser, userPath);
        var policyUser = ReadRegistry(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings");
        var policyMachine = ReadRegistry(Registry.LocalMachine, @"Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings");

        var api = WinHttpNative.TryReadIeConfig();
        var source = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        if (policyMachine.HasAny)
            source = @"HKLM\Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings";
        else if (policyUser.HasAny)
            source = @"HKCU\Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings";

        var server = First(policyMachine.ProxyServer, policyUser.ProxyServer, api.Proxy, registry.ProxyServer);
        var bypass = First(policyMachine.ProxyOverride, policyUser.ProxyOverride, api.Bypass, registry.ProxyOverride);
        var pac = First(policyMachine.AutoConfigUrl, policyUser.AutoConfigUrl, api.AutoConfigUrl, registry.AutoConfigUrl);
        var detect = api.Read ? api.AutoDetect : registry.AutoDetect;
        var enableFlag = policyMachine.ProxyEnable ?? policyUser.ProxyEnable ?? registry.ProxyEnable;
        var enable = enableFlag ?? !string.IsNullOrWhiteSpace(server);
        if (string.IsNullOrWhiteSpace(server))
            enable = false;

        return new WinInetSettings
        {
            ProxyEnable = enable,
            ProxyServer = string.IsNullOrWhiteSpace(server) ? null : server,
            ProxyOverride = string.IsNullOrWhiteSpace(bypass) ? null : bypass,
            AutoConfigUrl = string.IsNullOrWhiteSpace(pac) ? null : pac,
            AutoDetect = detect,
            Source = source,
            ReadError = api.Read ? null : api.Error
        };
    }

    private static string? First(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static RegistryBits ReadRegistry(RegistryKey hive, string path)
    {
        try
        {
            using var key = hive.OpenSubKey(path, writable: false);
            if (key == null)
                return default;
            var enable = key.GetValue("ProxyEnable") is int on ? on != 0 : (bool?)null;
            return new RegistryBits(
                true,
                enable,
                key.GetValue("ProxyServer") as string,
                key.GetValue("ProxyOverride") as string,
                key.GetValue("AutoConfigURL") as string,
                ReadAutoDetect(key));
        }
        catch
        {
            return default;
        }
    }

    private static bool ReadAutoDetect(RegistryKey key)
    {
        try
        {
            using var connections = key.OpenSubKey("Connections");
            if (connections?.GetValue("DefaultConnectionSettings") is not byte[] blob || blob.Length < 9)
                return false;
            return (blob[8] & 0x8) != 0;
        }
        catch
        {
            return false;
        }
    }

    private readonly record struct RegistryBits(
        bool HasAny,
        bool? ProxyEnable,
        string? ProxyServer,
        string? ProxyOverride,
        string? AutoConfigUrl,
        bool AutoDetect);
}

public sealed class WindowsWinHttpSource : IWinHttpSettingsSource
{
    public WinHttpSettings Read()
    {
        var read = WinHttpNative.TryReadDefault();
        if (!read.Read)
        {
            return new WinHttpSettings
            {
                Access = WinHttpAccess.Unknown,
                ReadError = read.Error
            };
        }

        var access = read.AccessType switch
        {
            3 => WinHttpAccess.NamedProxy,
            4 => WinHttpAccess.Automatic,
            _ when !string.IsNullOrWhiteSpace(read.Proxy) => WinHttpAccess.NamedProxy,
            _ => WinHttpAccess.NoProxy
        };

        return new WinHttpSettings
        {
            Access = access,
            Proxy = string.IsNullOrWhiteSpace(read.Proxy) ? null : read.Proxy,
            Bypass = string.IsNullOrWhiteSpace(read.Bypass) ? null : read.Bypass
        };
    }
}

public sealed class WindowsPacEvaluator : IPacEvaluator
{
    public PacEvaluation Evaluate(Uri url, bool autoDetect, string? autoConfigUrl)
    {
        if (!autoDetect && string.IsNullOrWhiteSpace(autoConfigUrl))
        {
            return new PacEvaluation { Succeeded = false, Error = "No PAC URL and auto-detect is off.", WpadFoundNothing = false };
        }

        var result = WinHttpNative.GetProxyForUrl(url.AbsoluteUri, autoDetect, autoConfigUrl);
        if (result.Ok)
        {
            return new PacEvaluation
            {
                Succeeded = true,
                ProxyList = result.ProxyList,
                Source = Describe(autoDetect, autoConfigUrl)
            };
        }

        var wpadOnly = autoDetect && string.IsNullOrWhiteSpace(autoConfigUrl);
        return new PacEvaluation
        {
            Succeeded = false,
            Error = result.Error,
            WpadFoundNothing = wpadOnly || result.NotFound,
            Source = Describe(autoDetect, autoConfigUrl)
        };
    }

    private static string Describe(bool autoDetect, string? autoConfigUrl)
    {
        if (!string.IsNullOrWhiteSpace(autoConfigUrl) && autoDetect)
            return "WPAD / " + autoConfigUrl;
        if (!string.IsNullOrWhiteSpace(autoConfigUrl))
            return autoConfigUrl;
        return "WPAD auto-detect";
    }
}

public sealed class TcpConnectProbe : ITcpProbe
{
    public async Task<bool> CanConnectAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await client.ConnectAsync(host, port, timeoutSource.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public sealed class WindowsListenerQuery : IListenerQuery
{
    public ListenerInfo? FindListener(string host, int port)
    {
        try
        {
            foreach (var row in TcpTable.Listeners())
            {
                if (row.Port != port)
                    continue;
                if (!AddressMatches(row.Address, host))
                    continue;
                return new ListenerInfo(row.Pid, ProcessName(row.Pid), row.Address.ToString());
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static bool AddressMatches(System.Net.IPAddress listen, string host)
    {
        if (System.Net.IPAddress.TryParse(host, out var parsed))
        {
            if (listen.Equals(parsed))
                return true;
            if (listen.Equals(System.Net.IPAddress.Any) && parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                return true;
            if (listen.Equals(System.Net.IPAddress.IPv6Any) &&
                (parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 || System.Net.IPAddress.IsLoopback(parsed)))
                return true;
            return false;
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return System.Net.IPAddress.IsLoopback(listen) || listen.Equals(System.Net.IPAddress.Any) || listen.Equals(System.Net.IPAddress.IPv6Any);

        return false;
    }

    private static string? ProcessName(int pid)
    {
        var handle = NativeProcess.OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero)
            return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            if (!NativeProcess.QueryFullProcessImageName(handle, 0, buffer, ref size))
                return null;
            return Path.GetFileName(buffer.ToString());
        }
        finally
        {
            NativeProcess.CloseHandle(handle);
        }
    }
}

internal static class NativeProcess
{
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr handle);
}
