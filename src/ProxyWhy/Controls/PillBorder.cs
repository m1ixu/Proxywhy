using System.Windows;
using System.Windows.Controls;

namespace ProxyWhy;

/// <summary>Border that is always a stadium: radius is half of the shorter side.</summary>
public class PillBorder : Border
{
    protected override Size ArrangeOverride(Size finalSize)
    {
        var radius = Math.Min(finalSize.Width, finalSize.Height) / 2;
        if (radius < 0)
            radius = 0;
        var current = CornerRadius;
        if (Math.Abs(current.TopLeft - radius) > 0.4)
            CornerRadius = new CornerRadius(radius);
        return base.ArrangeOverride(finalSize);
    }
}

public enum ButtonVariant
{
    Primary,
    Secondary,
    Ghost,
    Destructive
}

public class AppButton : Button
{
    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(ButtonVariant), typeof(AppButton),
        new FrameworkPropertyMetadata(ButtonVariant.Secondary));

    public ButtonVariant Variant
    {
        get => (ButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }
}

public class AppIconButton : Button;

public class GlassBar : Border;

public class AppCard : Border;
