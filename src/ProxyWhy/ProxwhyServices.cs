using ProxyWhy.Core;

namespace ProxyWhy;

public static class ProxwhyServices
{
    public static FileLogger Logger { get; } = new();

    public static MainViewModel CreateViewModel(IUserDialogs dialogs)
    {
        var files = new WindowsFileSystem();
        var processes = new WindowsProcessRunner();
        var pac = new WindowsPacEvaluator();
        IProxyResolver[] resolvers =
        [
            new ChromiumProxyResolver(pac, Logger),
            new FirefoxProxyResolver(files, pac, logger: Logger),
            new CurlProxyResolver(files, Logger),
            new GitProxyResolver(processes, files, Logger),
            new NpmProxyResolver(files, processes, Logger),
            new PipProxyResolver(files, Logger),
            new DotNetHttpClientProxyResolver(logger: Logger),
            new PowerShell7ProxyResolver(logger: Logger),
            new WindowsPowerShellProxyResolver(pac, Logger),
            new WinHttpServiceProxyResolver(pac, Logger)
        ];

        var layers = new ProxyLayerService(new WindowsWinInetSource(), new WindowsWinHttpSource(), new WindowsEnvironmentReader());
        var probes = new ProxyProbeService(new TcpConnectProbe(), new WindowsListenerQuery());
        var check = new ProxyCheckService(resolvers, probes);
        return new MainViewModel(layers, check, dialogs, Logger);
    }
}
