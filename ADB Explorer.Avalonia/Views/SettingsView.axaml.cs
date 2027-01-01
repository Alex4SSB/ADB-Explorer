using Avalonia.Controls.Shapes;
using Avalonia.VisualTree;
using ADB_Explorer.AvaloniaUI.Services;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class SettingsView : UserControl
{
    private readonly Transitions _pillTransitions =
    [
        new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) },
    ];

    private Control? _pillTarget;

    private PillFlight? _pillFlight;

    /// <summary>The Windows app's help on what adb is and where it's looked for.</summary>
    private async void OnAdbHelp(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is IUserPrompts prompts)
            await prompts.ShowMessageAsync(Strings.Resources.S_HELP_ON_ADB_TITLE, Strings.Resources.S_HELP_ON_ADB);
    }

    public SettingsView()
    {
        InitializeComponent();
        GroupList.LayoutUpdated += (_, _) => UpdatePill();
        GroupList.SelectionChanged += (_, _) => UpdatePill();
    }

    /// <summary>
    /// Marks the selected group; on a new selection the pill flies past the groups in between, as WinUI's,
    /// while animations are on. Scrolling or resizing follows the same row without animating.
    /// </summary>
    private void UpdatePill()
    {
        _pillFlight ??= new PillFlight(GroupPill, GroupPill.Height);
        if (GroupList.SelectedItem is not { } selected || GroupList.ContainerFromItem(selected) is not { IsEffectivelyVisible: true } row
            || row.TranslatePoint(new Point(0, (row.Bounds.Height - _pillFlight.Height) / 2), PillCanvas) is not { } point)
        {
            GroupPill.Opacity = 0;
            return;
        }

        // Each row's own pill stays hidden: a local value outranks the template's selected style
        foreach (var indicator in GroupList.GetVisualDescendants().OfType<Rectangle>().Where(r => r.Name == "SelectionIndicator"))
        {
            indicator.IsVisible = false;
        }

        // Scrolling or resizing moves the same row: follow it without flying
        var fly = _pillTarget is not null && row != _pillTarget;
        _pillTarget = row;
        GroupPill.Transitions = Motion.Enabled ? _pillTransitions : null;

        Canvas.SetLeft(GroupPill, point.X + 4);
        _pillFlight.MoveTo(Math.Round(point.Y), fly);

        GroupPill.Opacity = 1;
    }

    /// <summary>
    /// For UI tests: the selected row and the pill as drawn, in <paramref name="window"/>'s pixels, the pill's look,
    /// and how many rows show their own pill.
    /// </summary>
    internal string DescribePill(Visual window)
    {
        var rowText = "none";
        if (GroupList.ContainerFromIndex(GroupList.SelectedIndex) is { } row && row.TranslatePoint(default, window) is { } rowTop)
            rowText = FormattableString.Invariant($"{rowTop.X:0.#},{rowTop.Y:0.#},{row.Bounds.Width:0.#},{row.Bounds.Height:0.#}");

        var pillText = "none";
        if (GroupPill.TranslatePoint(default, window) is { } pillTop)
            pillText = FormattableString.Invariant($"{pillTop.X:0.#},{pillTop.Y:0.#},{GroupPill.Bounds.Width:0.#},{GroupPill.Bounds.Height:0.#}");

        var fill = (GroupPill.Fill as Avalonia.Media.ISolidColorBrush)?.Color.ToString() ?? "none";
        var accent = this.TryFindResource("NavigationViewSelectionIndicatorForeground", ActualThemeVariant, out var brush) && brush is Avalonia.Media.ISolidColorBrush solid
            ? solid.Color.ToString()
            : "none";
        var rowPills = GroupList.GetVisualDescendants().OfType<Rectangle>().Count(r => r.Name == "SelectionIndicator" && r.IsEffectivelyVisible);

        return FormattableString.Invariant(
            $"index={GroupList.SelectedIndex} row={rowText} pill={pillText} opacity={GroupPill.Opacity} radius={GroupPill.RadiusX} fill={fill} accent={accent} rowpills={rowPills} groups={GroupList.ItemCount}");
    }
}
