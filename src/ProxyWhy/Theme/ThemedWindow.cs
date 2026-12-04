using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace ProxyWhy;

public class ThemedWindow : Window
{
    public ThemedWindow()
    {
        WindowStyle = WindowStyle.None;
        Background = Brushes.Black;
        Foreground = Brushes.White;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        try
        {
            Icon = BitmapFrame.Create(
                new Uri("pack://application:,,,/Assets/AppIcon.ico", UriKind.Absolute),
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
        }
        catch (Exception)
        {
            // Resource missing at design time.
        }
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => ToggleMaximize()));
        CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand, (_, _) => SystemCommands.RestoreWindow(this)));
        StateChanged += (_, _) => CommandManager.InvalidateRequerySuggested();
        Loaded += OnFirstLoaded;
    }

    public bool IsMaximized => WindowState == WindowState.Maximized;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeWindow.RoundCorners(this);
    }

    public void DragWindow(MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left)
            return;
        if (args.ClickCount == 2 && ResizeMode != ResizeMode.NoResize)
        {
            ToggleMaximize();
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            var cursor = PointToScreen(args.GetPosition(this));
            SystemCommands.RestoreWindow(this);
            UpdateLayout();
            var ratio = cursor.X / SystemParameters.PrimaryScreenWidth;
            Left = cursor.X - (ActualWidth * ratio);
            Top = cursor.Y - 16;
        }

        try { DragMove(); }
        catch (InvalidOperationException) { /* drag ended */ }
    }

    public void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void OnFirstLoaded(object sender, RoutedEventArgs args)
    {
        Loaded -= OnFirstLoaded;
        if (Content is UIElement content)
            ThemeMotion.PlayAppear(content);
    }
}

internal static class ThemeMotion
{
    public static readonly bool Enabled = SystemParameters.ClientAreaAnimation;
    public static readonly int HoverMs = Enabled ? 150 : 0;
    public static readonly int FadeMs = Enabled ? 220 : 0;
    public static readonly int PanelMs = Enabled ? 300 : 0;
    public static readonly IEasingFunction Ease = new ThemeEase();

    public static DoubleAnimation Fade(double from, double to, int ms) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease };

    public static DoubleAnimation Slide(double from, double to, int ms) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease };

    public static void PlayAppear(UIElement target)
    {
        if (!Enabled)
            return;
        target.Opacity = 0;
        var transform = new TranslateTransform(0, 6);
        target.RenderTransform = transform;
        target.BeginAnimation(UIElement.OpacityProperty, Fade(0, 1, FadeMs));
        transform.BeginAnimation(TranslateTransform.YProperty, Slide(6, 0, FadeMs));
    }

    public static void PlayDialog(UIElement target)
    {
        if (!Enabled)
            return;
        target.Opacity = 0;
        var scale = new ScaleTransform(0.96, 0.96);
        target.RenderTransformOrigin = new Point(0.5, 0.5);
        target.RenderTransform = scale;
        target.BeginAnimation(UIElement.OpacityProperty, Fade(0, 1, FadeMs));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Slide(0.96, 1, FadeMs));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Slide(0.96, 1, FadeMs));
    }
}

internal sealed class ThemeEase : IEasingFunction
{
    private static readonly KeySpline Spline = new(0.2, 0.8, 0.2, 1);

    public double Ease(double normalizedTime) => Spline.GetSplineProgress(normalizedTime);
}

internal static class NativeWindow
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    public static void RoundCorners(Window window)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        var preference = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
