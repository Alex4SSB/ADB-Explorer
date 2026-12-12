namespace ADB_Explorer.Converters;

/// <summary>A location's 16px icon content, for templates (the icon is an extension member, which bindings can't reach).</summary>
public sealed class LocationIconConverter : IValueConverter
{
    public static LocationIconConverter Instance { get; } = new();

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => (value as AdbLocation)?.Icon?.IconContent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
