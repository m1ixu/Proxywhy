using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;

namespace ProxyWhy;

public enum IconKind
{
    Globe,
    Folder,
    Refresh,
    Copy,
    Download,
    More,
    FileCode,
    Alert,
    Shield,
    Close,
    Minimize,
    Maximize,
    Restore,
    ChevronDown,
    Inbox,
    Wifi,
    WifiOff,
    Check
}

public sealed class LucideIcon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(IconKind), typeof(LucideIcon),
        new FrameworkPropertyMetadata(IconKind.Globe, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize), typeof(double), typeof(LucideIcon),
        new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = Control.ForegroundProperty.AddOwner(
        typeof(LucideIcon),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    public IconKind Kind
    {
        get => (IconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = IconSize;
        return new Size(size, size);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var size = IconSize;
        if (size <= 0)
            return;

        var scale = size / 24.0;
        var brush = Foreground ?? Brushes.White;
        var pen = new Pen(brush, 1.75 / scale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
            MiterLimit = 1
        };
        if (pen.CanFreeze)
            pen.Freeze();

        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        Draw(drawingContext, pen, Kind);
        drawingContext.Pop();
    }

    private static void Draw(DrawingContext dc, Pen pen, IconKind kind)
    {
        switch (kind)
        {
            case IconKind.Globe:
                dc.DrawEllipse(null, pen, new Point(12, 12), 10, 10);
                Stroke(dc, pen, "M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20");
                Stroke(dc, pen, "M2 12h20");
                break;
            case IconKind.Folder:
                Stroke(dc, pen, "M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z");
                break;
            case IconKind.Refresh:
                Stroke(dc, pen, "M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8");
                Stroke(dc, pen, "M21 3v5h-5");
                Stroke(dc, pen, "M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16");
                Stroke(dc, pen, "M8 16H3v5");
                break;
            case IconKind.Copy:
                Stroke(dc, pen, "M8 8h12a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H10a2 2 0 0 1-2-2V10a2 2 0 0 1 2-2Z");
                Stroke(dc, pen, "M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2");
                break;
            case IconKind.Download:
                Stroke(dc, pen, "M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4");
                Stroke(dc, pen, "M7 10l5 5 5-5");
                Stroke(dc, pen, "M12 15V3");
                break;
            case IconKind.More:
                dc.DrawEllipse(null, pen, new Point(12, 12), 1, 1);
                dc.DrawEllipse(null, pen, new Point(19, 12), 1, 1);
                dc.DrawEllipse(null, pen, new Point(5, 12), 1, 1);
                break;
            case IconKind.FileCode:
                Stroke(dc, pen, "M6 22h12a2 2 0 0 0 2-2V7.5L14.5 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2Z");
                Stroke(dc, pen, "M14 2v6h6");
                Stroke(dc, pen, "M10 13l-2 2 2 2");
                Stroke(dc, pen, "M14 13l2 2-2 2");
                break;
            case IconKind.Alert:
                Stroke(dc, pen, "M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0Z");
                Stroke(dc, pen, "M12 9v4");
                Stroke(dc, pen, "M12 17h.01");
                break;
            case IconKind.Shield:
                Stroke(dc, pen, "M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z");
                break;
            case IconKind.Close:
                Stroke(dc, pen, "M18 6L6 18");
                Stroke(dc, pen, "M6 6l12 12");
                break;
            case IconKind.Minimize:
                Stroke(dc, pen, "M5 12h14");
                break;
            case IconKind.Maximize:
                Stroke(dc, pen, "M5 5h14a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2Z");
                break;
            case IconKind.Restore:
                Stroke(dc, pen, "M8 8h10a2 2 0 0 1 2 2v10");
                Stroke(dc, pen, "M4 4h12a2 2 0 0 1 2 2v12H6a2 2 0 0 1-2-2V4Z");
                break;
            case IconKind.ChevronDown:
                Stroke(dc, pen, "M6 9l6 6 6-6");
                break;
            case IconKind.Inbox:
                Stroke(dc, pen, "M22 12h-6l-2 3h-4l-2-3H2");
                Stroke(dc, pen, "M5.45 5.11L2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z");
                break;
            case IconKind.Wifi:
                Stroke(dc, pen, "M12 20h.01");
                Stroke(dc, pen, "M2 8.82a15 15 0 0 1 20 0");
                Stroke(dc, pen, "M5 12.86a10 10 0 0 1 14 0");
                Stroke(dc, pen, "M8.5 16.43a5 5 0 0 1 7 0");
                break;
            case IconKind.WifiOff:
                Stroke(dc, pen, "M12 20h.01");
                Stroke(dc, pen, "M8.5 16.43a5 5 0 0 1 7 0");
                Stroke(dc, pen, "M2 2l20 20");
                Stroke(dc, pen, "M5 12.86a10 10 0 0 1 3.22-2.13");
                Stroke(dc, pen, "M2 8.82a15 15 0 0 1 4.17-2.65");
                break;
            case IconKind.Check:
                Stroke(dc, pen, "M20 6L9 17l-5-5");
                break;
        }
    }

    private static void Stroke(DrawingContext dc, Pen pen, string data)
    {
        var geometry = Geometry.Parse(data);
        if (geometry.CanFreeze)
            geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }
}
