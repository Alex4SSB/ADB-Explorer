namespace ADB_Explorer.Converters;

/// <summary>The battery glyph from a battery's level and charging state.</summary>
public sealed class BatteryIconConverter : IMultiValueConverter
{
    public static BatteryIconConverter Instance { get; } = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [byte level, Battery.ChargingState state] || state is Battery.ChargingState.Unknown)
            return FluentBatteryGeometries.Unknown;

        return FluentBatteryGeometries.Get(level, state is Battery.ChargingState.Charging);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
