namespace ADB_Explorer.Controls;

/// <summary>
/// A header (first child) and content (second child) side by side: the content takes the space the scope's widest
/// header leaves, at least <see cref="HeaderFillLayout.MinContent"/>, <see cref="HeaderFillLayout.Gap"/> away from it.
/// </summary>
public class HeaderFillPanel : Panel
{
    public static readonly DependencyProperty ScopeProperty =
        DependencyProperty.RegisterAttached("Scope", typeof(HeaderFillScope), typeof(HeaderFillPanel),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, OnScopeChanged));

    public static HeaderFillScope? GetScope(DependencyObject element) => (HeaderFillScope?)element.GetValue(ScopeProperty);

    public static void SetScope(DependencyObject element, HeaderFillScope? value) => element.SetValue(ScopeProperty, value);

    private HeaderFillScope? _scope;
    private double _headerWidth;
    private double _contentWidth;

    public HeaderFillPanel()
    {
        Loaded += (_, _) => Attach(GetScope(this));
        Unloaded += (_, _) => Attach(null);
    }

    private static void OnScopeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HeaderFillPanel { IsLoaded: true } panel)
            panel.Attach(e.NewValue as HeaderFillScope);
    }

    private void Attach(HeaderFillScope? scope)
    {
        if (_scope is not null)
        {
            _scope.WidestChanged -= InvalidateMeasure;
            _scope.Remove(this);
        }

        _scope = scope;
        if (_scope is not null)
            _scope.WidestChanged += InvalidateMeasure;

        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count < 2)
            return default;

        UIElement header = InternalChildren[0], content = InternalChildren[1];

        header.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _scope?.Report(this, header.DesiredSize.Width);

        (_headerWidth, _contentWidth) = HeaderFillLayout.Split(availableSize.Width, _scope?.Widest ?? header.DesiredSize.Width);
        header.Measure(new Size(_headerWidth, availableSize.Height));
        content.Measure(new Size(_contentWidth, availableSize.Height));

        var width = double.IsInfinity(availableSize.Width)
            ? _headerWidth + HeaderFillLayout.Gap + _contentWidth
            : availableSize.Width;

        return new(width, Math.Max(header.DesiredSize.Height, content.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count < 2)
            return finalSize;

        UIElement header = InternalChildren[0], content = InternalChildren[1];

        // The content keeps its measured width and ends at the panel's end; the header gets the rest
        var contentWidth = Math.Min(_contentWidth, finalSize.Width);
        var headerWidth = Math.Max(0, finalSize.Width - contentWidth - HeaderFillLayout.Gap);

        header.Arrange(new Rect(0, (finalSize.Height - header.DesiredSize.Height) / 2, headerWidth, header.DesiredSize.Height));
        content.Arrange(new Rect(finalSize.Width - contentWidth, (finalSize.Height - content.DesiredSize.Height) / 2, contentWidth, content.DesiredSize.Height));

        return finalSize;
    }
}
