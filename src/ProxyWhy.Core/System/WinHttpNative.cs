using System.Runtime.InteropServices;

namespace ProxyWhy.Core;

internal static class WinHttpNative
{
    private const uint AccessTypeNoProxy = 1;
    private const uint AutoProxyAutoDetect = 0x1;
    private const uint AutoProxyConfigUrl = 0x2;
    private const uint AutoDetectDhcp = 0x1;
    private const uint AutoDetectDns = 0x2;

    public static IeRead TryReadIeConfig()
    {
        var config = new CurrentUserIeProxyConfig();
        if (!WinHttpGetIEProxyConfigForCurrentUser(ref config))
        {
            return new IeRead(false, false, null, null, null, "WinHttpGetIEProxyConfigForCurrentUser failed: " + Marshal.GetLastWin32Error());
        }

        return new IeRead(
            true,
            config.AutoDetect,
            PtrToStringAndFree(config.AutoConfigUrl),
            PtrToStringAndFree(config.Proxy),
            PtrToStringAndFree(config.Bypass),
            null);
    }

    public static DefaultRead TryReadDefault()
    {
        var info = new ProxyInfo();
        if (!WinHttpGetDefaultProxyConfiguration(ref info))
        {
            return new DefaultRead(false, 0, null, null, "WinHttpGetDefaultProxyConfiguration failed: " + Marshal.GetLastWin32Error());
        }

        return new DefaultRead(true, info.AccessType, PtrToStringAndFree(info.Proxy), PtrToStringAndFree(info.Bypass), null);
    }

    public static PacRead GetProxyForUrl(string url, bool autoDetect, string? autoConfigUrl)
    {
        var session = WinHttpOpen("Proxwhy/1.0", AccessTypeNoProxy, null, null, 0);
        if (session == IntPtr.Zero)
            return new PacRead(false, null, false, "WinHttpOpen failed: " + Marshal.GetLastWin32Error());

        try
        {
            WinHttpSetTimeouts(session, 3000, 3000, 3000, 5000);
            var options = new AutoProxyOptions
            {
                AutoLogon = true
            };
            if (autoDetect)
            {
                options.Flags |= AutoProxyAutoDetect;
                options.AutoDetectFlags = AutoDetectDhcp | AutoDetectDns;
            }

            if (!string.IsNullOrWhiteSpace(autoConfigUrl))
            {
                options.Flags |= AutoProxyConfigUrl;
                options.AutoConfigUrl = autoConfigUrl;
            }

            if (!WinHttpGetProxyForUrl(session, url, ref options, out var info))
            {
                var error = Marshal.GetLastWin32Error();
                var notFound = error is 12180 or 12167 or 12178;
                return new PacRead(false, null, notFound, "WinHttpGetProxyForUrl failed: " + error);
            }

            var list = PtrToStringAndFree(info.Proxy);
            _ = PtrToStringAndFree(info.Bypass);
            if (string.IsNullOrWhiteSpace(list))
                return new PacRead(true, "DIRECT", false, null);
            return new PacRead(true, list, false, null);
        }
        finally
        {
            WinHttpCloseHandle(session);
        }
    }

    private static string? PtrToStringAndFree(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
            return null;
        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            GlobalFree(pointer);
        }
    }

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WinHttpGetIEProxyConfigForCurrentUser(ref CurrentUserIeProxyConfig config);

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WinHttpGetDefaultProxyConfiguration(ref ProxyInfo info);

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr WinHttpOpen(string? agent, uint accessType, string? proxy, string? bypass, uint flags);

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WinHttpGetProxyForUrl(IntPtr session, string url, ref AutoProxyOptions options, out ProxyInfo info);

    [DllImport("winhttp.dll", SetLastError = true)]
    private static extern bool WinHttpCloseHandle(IntPtr handle);

    [DllImport("winhttp.dll", SetLastError = true)]
    private static extern bool WinHttpSetTimeouts(IntPtr handle, int resolve, int connect, int send, int receive);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CurrentUserIeProxyConfig
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool AutoDetect;
        public IntPtr AutoConfigUrl;
        public IntPtr Proxy;
        public IntPtr Bypass;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProxyInfo
    {
        public uint AccessType;
        public IntPtr Proxy;
        public IntPtr Bypass;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AutoProxyOptions
    {
        public uint Flags;
        public uint AutoDetectFlags;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? AutoConfigUrl;
        public IntPtr ReservedPointer;
        public uint Reserved;
        [MarshalAs(UnmanagedType.Bool)]
        public bool AutoLogon;
    }

    internal readonly record struct IeRead(bool Read, bool AutoDetect, string? AutoConfigUrl, string? Proxy, string? Bypass, string? Error);
    internal readonly record struct DefaultRead(bool Read, uint AccessType, string? Proxy, string? Bypass, string? Error);
    internal readonly record struct PacRead(bool Ok, string? ProxyList, bool NotFound, string? Error);
}
