using System.Windows;
using System.Windows.Threading;

namespace ProxyWhy;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
                ProxwhyServices.Logger.Error("Unhandled exception.", exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ProxwhyServices.Logger.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!SystemParameters.ClientAreaAnimation)
        {
            Resources["Duration.Hover"] = new Duration(TimeSpan.Zero);
            Resources["Duration.Fade"] = new Duration(TimeSpan.Zero);
            Resources["Duration.Panel"] = new Duration(TimeSpan.Zero);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        ProxwhyServices.Logger.Error("UI exception.", args.Exception);
        var detail = args.Exception.Message;
        if (args.Exception.InnerException != null)
            detail += "\n\n" + args.Exception.InnerException.Message;
        MessageBox.Show(
            "Something went wrong. The details were written to the log in %LOCALAPPDATA%\\ProxyWhy\\logs.\n\n" + detail,
            "Proxwhy");
        args.Handled = true;
    }
}
