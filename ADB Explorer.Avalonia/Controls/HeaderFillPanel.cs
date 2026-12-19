using ADB_Explorer.Helpers;
using Avalonia;
using Avalonia.Controls;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>As the Windows app's HeaderFillPanel: a header and content side by side, the content widening into free space.</summary>
public sealed class HeaderFillPanel : Panel
{
    public static readonly AttachedProperty<HeaderFillScope?> ScopeProperty =
        AvaloniaProperty.RegisterAttached<HeaderFillPanel, Control, HeaderFillScope?>("Scope", inherits: true);

    public static HeaderFillScope? GetScope(Control element) => element.GetValue(ScopeProperty);

    public static void SetScope(Control element, HeaderFillScope? value) => element.SetValue(ScopeProperty, value);

    private HeaderFillScope? _scope;
    private double _contentWidth;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attach(GetScope(this));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attach(null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ScopeProperty && VisualRoot is not null)
            Attach(change.GetNewValue<HeaderFillScope?>());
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
        if (Children.Count < 2)
            return default;

        Control header = Children[0], content = Children[1];

        header.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _scope?.Report(this, header.DesiredSize.Width);

        (var headerWidth, _contentWidth) = HeaderFillLayout.Split(availableSize.Width, _scope?.Widest ?? header.DesiredSize.Width);
        header.Measure(new Size(headerWidth, availableSize.Height));
        content.Measure(new Size(_contentWidth, availableSize.Height));

        var width = double.IsInfinity(availableSize.Width)
            ? headerWidth + HeaderFillLayout.Gap + _contentWidth
            : availableSize.Width;

        return new(width, Math.Max(header.DesiredSize.Height, content.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count < 2)
            return finalSize;

        Control header = Children[0], content = Children[1];

        // The content keeps its measured width and ends at the panel's end; the header gets the rest
        var contentWidth = Math.Min(_contentWidth, finalSize.Width);
        var headerWidth = Math.Max(0, finalSize.Width - contentWidth - HeaderFillLayout.Gap);

        header.Arrange(new Rect(0, (finalSize.Height - header.DesiredSize.Height) / 2, headerWidth, header.DesiredSize.Height));
        content.Arrange(new Rect(finalSize.Width - contentWidth, (finalSize.Height - content.DesiredSize.Height) / 2, contentWidth, content.DesiredSize.Height));

        return finalSize;
    }
}
