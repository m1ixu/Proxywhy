using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ProxyWhy.Core;

namespace ProxyWhy;

public sealed class BoolToVisConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (Invert)
            flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class NullOrEmptyToVisConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var empty = value is null or "" or "—" || (value is string text && string.IsNullOrWhiteSpace(text));
        var show = Invert ? !empty : empty;
        return show ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class IntEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (!TryInt(value, out var actual) || !TryInt(parameter, out var expected))
            return targetType == typeof(Visibility) ? Visibility.Collapsed : false;
        var equal = actual == expected;
        if (targetType == typeof(Visibility))
            return equal ? Visibility.Visible : Visibility.Collapsed;
        return equal;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is true && TryInt(parameter, out var expected))
            return expected;
        return Binding.DoNothing;
    }

    private static bool TryInt(object? value, out int result)
    {
        switch (value)
        {
            case int number:
                result = number;
                return true;
            case string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                result = parsed;
                return true;
            default:
                result = 0;
                return false;
        }
    }
}

public sealed class VerdictBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var name = value switch
        {
            ProxyVerdict verdict => verdict.ToString(),
            string text => text,
            _ => ""
        };

        var key = name.ToLowerInvariant() switch
        {
            "proxy" => "Brush.Accent",
            "direct" => "Brush.TextMuted",
            "bypassed" => "Brush.TextSecondary",
            _ => "Brush.TextMuted"
        };

        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class VerdictFillConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var name = value switch
        {
            ProxyVerdict verdict => verdict.ToString(),
            string text => text,
            _ => ""
        };

        var key = name.ToLowerInvariant() switch
        {
            "proxy" => "Brush.AccentSoft",
            _ => "Brush.BgElevated"
        };

        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ReachableBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is true ? "Brush.TextSecondary" : "Brush.Danger";
        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
