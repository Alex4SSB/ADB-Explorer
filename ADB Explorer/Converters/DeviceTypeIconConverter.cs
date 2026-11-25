namespace ADB_Explorer.Converters;

/// <summary>A device card's type icon from its type, its glyph and whether it's a QR pairing service.</summary>
public sealed class DeviceTypeIconConverter : IMultiValueConverter
{
    public static DeviceTypeIconConverter Instance { get; } = new();

    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [DeviceType type, var typeIcon, bool isQrCodeService])
            return null;

        return type switch
        {
            DeviceType.Local => new BaseIcon(FluentPathGeometries.UsbDevice, 28).IconContent,
            DeviceType.Remote => new BaseIcon(FluentPathGeometries.Wifi, 28).IconContent,
            DeviceType.Emulator => new BaseIcon(FluentPathGeometries.Bot, 28).IconContent,
            DeviceType.EmulatorPackage => new BaseIcon(FluentPathGeometries.BotFilled, 28).IconContent,
            DeviceType.Service when !isQrCodeService => new BaseIcon(() => new WifiSearchIcon(), 28).IconContent,
            DeviceType.New => new BaseIcon(() => new PhoneAddIcon(), 28).IconContent,
            DeviceType.History => new BaseIcon(new PhoneSaveIcon(), 28).IconContent,
            // WSA keeps its Segoe glyph; the feature only exists on Windows
            DeviceType.WSA => new BaseIcon("\uE78A", 28).IconContent,
            _ when typeIcon is AppIcon icon => new BaseIcon(icon, 28).IconContent,
            _ => null,
        };
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
