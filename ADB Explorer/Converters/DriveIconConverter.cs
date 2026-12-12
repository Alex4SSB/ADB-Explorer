namespace ADB_Explorer.Converters;

/// <summary>A drive card's icon from its type and whether its trash is empty.</summary>
public sealed class DriveIconConverter : IMultiValueConverter
{
    public static DriveIconConverter Instance { get; } = new();

    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [AbstractDrive.DriveType type, bool trashEmpty])
            return null;

        // Read at 2x the display size so the icon stays sharp under monitor scaling above 100%
        return DriveVisuals.GetDriveIcon(type, 48, trashEmpty, 96)?.IconContent;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
