namespace ADB_Explorer.Controls;

/// <summary>The status bar's thumbnail loading sign; <see cref="ThumbnailProgress"/> says when it shows.</summary>
public partial class ThumbProgressTooltip : UserControl
{
    public BitmapSource? Icon
    {
        get => (BitmapSource?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(BitmapSource),
            typeof(ThumbProgressTooltip), new PropertyMetadata(null));

    public ThumbProgressTooltip()
    {
        InitializeComponent();
    }
}
