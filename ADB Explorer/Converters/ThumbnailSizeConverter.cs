namespace ADB_Explorer.Converters;

/// <summary>
/// Converts a <see cref="ThumbnailSize"/> to a <see cref="double"/> dimension value.
/// The converter parameter specifies which dimension: ContainerWidth, ContainerHeight, ImageMaxWidth, ImageMaxHeight, LabelMaxHeight, EditWidth, OverlayMaxWidth.
/// </summary>
public class ThumbnailSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not ThumbnailSize size || parameter is not string dim)
            return DependencyProperty.UnsetValue;

        return dim switch
        {
            "ContainerWidth" => size switch
            {
                ThumbnailSize.Medium => 80d,
                ThumbnailSize.Large => 116d,
                _ => 210d,
            },
            "ContainerHeight" => size switch
            {
                ThumbnailSize.Medium => 126d,
                ThumbnailSize.Large => 142d,
                _ => 230d,
            },
            "ImageMaxWidth" => size switch
            {
                ThumbnailSize.Medium => 60d,
                ThumbnailSize.Large => 96d,
                _ => 192d,
            },
            "ImageMaxHeight" => size switch
            {
                ThumbnailSize.Medium => 55d,
                ThumbnailSize.Large => 96d,
                _ => 170d,
            },
            "LabelMaxHeight" => size switch
            {
                ThumbnailSize.Medium => 70d,
                ThumbnailSize.Large => 54d,
                _ => 60d,
            },
            "EditWidth" => size switch
            {
                ThumbnailSize.Medium => 80d,
                ThumbnailSize.Large => 116d,
                _ => 210d,
            },
            "OverlayMaxWidth" => size switch
            {
                ThumbnailSize.Medium => 50d,
                ThumbnailSize.Large => 80d,
                _ => 160d,
            },
            "LinkWidth" => size switch
            {
                ThumbnailSize.Medium => 48d,
                ThumbnailSize.Large => 48d,
                _ => 64d,
            },
            _ => DependencyProperty.UnsetValue,
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
