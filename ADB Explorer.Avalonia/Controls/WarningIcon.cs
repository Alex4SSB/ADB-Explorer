using ADB_Explorer.Models.Icons;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>The Windows app's WarningIcon: a black exclamation mark on a yellow triangle.</summary>
public sealed class WarningIcon : Panel
{
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<WarningIcon, double>(nameof(Size), 20);

    public WarningIcon()
    {
        // Painted, so the tooltip opens anywhere over it
        Background = Brushes.Transparent;

        Children.Add(Layer(AppIcon.StatusTriangle, new SolidColorBrush(Color.Parse("#FCCB58"))));
        Children.Add(Layer(AppIcon.StatusExclamation, Brushes.Black));
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private AppIconView Layer(AppIcon icon, IBrush brush) => new()
    {
        Icon = icon,
        IsBold = true,
        Foreground = brush,
        [!AppIconView.SizeProperty] = this[!SizeProperty],
    };
}
