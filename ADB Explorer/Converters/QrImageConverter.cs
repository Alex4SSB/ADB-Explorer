namespace ADB_Explorer.Converters;

/// <summary>The pairing QR code's image, from the payload in <see cref="MdnsService.PairingQrClass.PairingString"/>.</summary>
public sealed class QrImageConverter : IValueConverter
{
    public static QrImageConverter Instance { get; } = new();

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string { Length: > 0 } pairingString)
            return null;

        var background = (SolidColorBrush)App.Current.FindResource("QrBackgroundBrush");
        var foreground = (SolidColorBrush)App.Current.FindResource("QrForegroundBrush");

        return QrGenerator.GenerateQR(pairingString, background, foreground);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
