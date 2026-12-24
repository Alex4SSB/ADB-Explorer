using ADB_Explorer.Helpers;
using ADB_Explorer.Models.Icons;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using R = ADB_Explorer.Strings.Resources;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>The naming rules, each checked or crossed out as the name is typed, next to its box: the Windows app's RenameTooltip.</summary>
public sealed class NameChecklist
{
    private const double Gap = 8;

    private readonly AppIconView[] _icons;
    private readonly Popup _popup;
    private TextBox? _box;

    public NameChecklist()
    {
        string[] rules = [R.S_POPUP_UNIX_NAMING, R.S_POPUP_RESTRICTED_NAMING, R.S_POPUP_WINDOWS_NAMING, R.S_POPUP_DRIVE_ROOT_NAMING, R.S_POPUP_UNIQUE_NAME];
        _icons = [.. rules.Select(_ => new AppIconView { Size = 20, IsBold = true })];

        var rows = new StackPanel();
        foreach (var (rule, icon) in rules.Zip(_icons))
        {
            rows.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children = { icon, new TextBlock { Text = rule, FontSize = 14, VerticalAlignment = VerticalAlignment.Center } },
            });
        }

        var border = new Border { Padding = new Thickness(12), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = rows };
        border[!Border.BackgroundProperty] = border.GetResourceObservable("MenuFlyoutPresenterBackground").ToBinding();
        border[!Border.BorderBrushProperty] = border.GetResourceObservable("MenuFlyoutPresenterBorderBrush").ToBinding();

        _popup = new Popup { Child = border, IsHitTestVisible = false, VerticalOffset = Gap };
    }

    /// <summary>Below the box, or above it where there's no room, until its edit ends.</summary>
    public void Show(TextBox box, bool isCentered)
    {
        Close();

        _box = box;
        box.PropertyChanged += OnBoxChanged;
        box.DetachedFromVisualTree += OnBoxDetached;

        ((ISetLogicalParent)_popup).SetParent(box);
        _popup.PlacementTarget = box;
        _popup.Placement = isCentered ? PlacementMode.Bottom : PlacementMode.BottomEdgeAlignedLeft;

        // Its place is taken once: only after the box was scrolled into view
        Dispatcher.UIThread.Post(() => _popup.IsOpen = _box == box, DispatcherPriority.Background);
    }

    public void Update(RenameCheck check, bool isChecking = false)
    {
        bool[] results = [check.UnixLegal, check.NamingLegal, check.WindowsLegal, check.DriveRootLegal, check.Unique];
        foreach (var (icon, isMet) in _icons.Zip(results))
        {
            SetIcon(icon, isMet ? AppIcon.StatusCheckmark : AppIcon.StatusDismiss, isMet ? "NewDeviceAltBorder" : "TrashDriveAltBorder");
        }

        if (isChecking)
            SetIcon(_icons[^1], AppIcon.Question, "SystemFillColorCautionBrush");
    }

    private static void SetIcon(AppIconView view, AppIcon icon, string brush)
    {
        view.Icon = icon;
        view[!AppIconView.ForegroundProperty] = view.GetResourceObservable(brush).ToBinding();
    }

    private void OnBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty && sender is TextBox { IsVisible: false })
            Close();
    }

    private void OnBoxDetached(object? sender, VisualTreeAttachmentEventArgs e) => Close();

    private void Close()
    {
        if (_box is not { } box)
            return;

        _box = null;
        box.PropertyChanged -= OnBoxChanged;
        box.DetachedFromVisualTree -= OnBoxDetached;

        _popup.IsOpen = false;
        ((ISetLogicalParent)_popup).SetParent(null);
    }
}
