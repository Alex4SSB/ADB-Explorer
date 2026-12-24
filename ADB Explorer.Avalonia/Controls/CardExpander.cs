using ADB_Explorer.AvaloniaUI.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>A settings card that opens to show its content, as WPF UI's CardExpander; styled in SettingsView.axaml.</summary>
[TemplatePart("PART_ContentHost", typeof(Control))]
[PseudoClasses(":expanded")]
public class CardExpander : HeaderedContentControl
{
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<CardExpander, bool>(nameof(IsExpanded), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<CardExpander, object?>(nameof(Icon));

    private Control? _host;

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _host = e.NameScope.Find<Control>("PART_ContentHost");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsExpandedProperty)
            return;

        // The content shows under :expanded, inside a host that's always there to be resized
        if (_host is null)
            PseudoClasses.Set(":expanded", IsExpanded);
        else
            Motion.AnimateHeight(_host, () => PseudoClasses.Set(":expanded", IsExpanded));
    }
}
