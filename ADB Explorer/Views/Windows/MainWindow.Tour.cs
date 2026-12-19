namespace ADB_Explorer.Views.Windows;

/// <summary>A short tour: a callout beside each main area of the window, one at a time.</summary>
public partial class MainWindow
{
    private sealed record TourStop(Func<FrameworkElement?> Target, string Title, string Text, PlacementMode Placement);

    private Popup? _tourPopup;
    private int _tourIndex;
    private List<TourStop> _tourStops = [];

    /// <summary>The title of the tour's current stop, or <see langword="null"/> when it isn't running.</summary>
    internal string? TourStopTitle => _tourPopup is { IsOpen: true } ? _tourStops[_tourIndex].Title : null;

#if DEBUG
    /// <summary>The open callout, which window shots must draw themselves as it's a separate window.</summary>
    internal FrameworkElement? OpenTourCallout => _tourPopup?.Child as FrameworkElement;

    internal void NextTourStop()
    {
        if (_tourPopup is null || _tourIndex == _tourStops.Count - 1)
            return;

        _tourIndex++;
        ShowTourStop();
    }
#endif

    private void InitializeTour()
    {
        NewUserHelp.TourRequested += (_, _) => App.SafeInvoke(StartTour);

        // The callout is its own window, so it'd stay behind when this one moves or loses focus
        Deactivated += (_, _) => EndTour();
        LocationChanged += (_, _) => EndTour();
        SizeChanged += (_, _) => EndTour();
    }

    private void StartTour()
    {
        EndTour();

        _tourStops =
        [
            new(() => TabStrip, Strings.Resources.S_TOUR_TABS_TITLE, Strings.Resources.S_TOUR_TABS, PlacementMode.Bottom),
            new(() => NavBarHost, Strings.Resources.S_TOUR_NAVBAR_TITLE, Strings.Resources.S_TOUR_NAVBAR, PlacementMode.Bottom),
            new(() => NavigationPane, Strings.Resources.S_TOUR_PANE_TITLE, Strings.Resources.S_TOUR_PANE, PlacementMode.Right),
            new(() => RootNavigation, Strings.Resources.S_TOUR_FILES_TITLE, Strings.Resources.S_TOUR_FILES, PlacementMode.Center),
            new(() => TitleMenu, Strings.Resources.S_TOUR_MENU_TITLE, Strings.Resources.S_TOUR_MENU, PlacementMode.Bottom),
            new(() => null, Strings.Resources.S_TOUR_DONE_TITLE, Strings.Resources.S_TOUR_DONE, PlacementMode.Center),
        ];

        _tourIndex = 0;
        ShowTourStop();
    }

    private void EndTour()
    {
        if (_tourPopup is null)
            return;

        _tourPopup.IsOpen = false;
        _tourPopup = null;
    }

    private void ShowTourStop()
    {
        EndTour();

        // Skip areas that aren't on screen, e.g. the navigation row outside the Explorer
        while (_tourIndex < _tourStops.Count - 1 && _tourStops[_tourIndex].Target() is { IsVisible: false })
        {
            _tourIndex++;
        }

        var stop = _tourStops[_tourIndex];
        var placement = stop.Placement;
        UIElement target = RootNavigation;

        // The last stop isn't about one area, so it sits in the middle
        if (stop.Target() is { } area)
            target = area;
        else
            placement = PlacementMode.Center;

        _tourPopup = new Popup
        {
            AllowsTransparency = true,
            StaysOpen = true,
            PlacementTarget = target,
            Placement = placement,
            Child = TourCallout(stop),
            FlowDirection = FlowDirection,
        };

        // Overlap the side pane a little, and leave a gap below a row
        if (placement is PlacementMode.Right)
            _tourPopup.HorizontalOffset = -12;
        else if (placement is PlacementMode.Bottom)
            _tourPopup.VerticalOffset = 4;

        _tourPopup.IsOpen = true;
    }

    private UIElement TourCallout(TourStop stop)
    {
        var title = new TextBlock
        {
            Text = stop.Title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new(0, 0, 0, 6),
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

        var text = new TextBlock { Text = stop.Text, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

        var counter = new TextBlock
        {
            Text = string.Format(Strings.Resources.S_SETUP_STEP_OF, _tourIndex + 1, _tourStops.Count),
            VerticalAlignment = VerticalAlignment.Center,
        };
        counter.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var isLast = _tourIndex == _tourStops.Count - 1;
        var next = new Wpf.Ui.Controls.Button
        {
            Content = isLast ? Strings.Resources.S_SETUP_FINISH : Strings.Resources.S_SETUP_NEXT,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
            Margin = new(8, 0, 0, 0),
        };
        next.Click += (_, _) =>
        {
            if (isLast)
            {
                EndTour();
                return;
            }

            _tourIndex++;
            ShowTourStop();
        };

        var close = new Wpf.Ui.Controls.Button { Content = Strings.Resources.S_SKIP };
        close.Click += (_, _) => EndTour();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (!isLast)
            buttons.Children.Add(close);

        buttons.Children.Add(next);

        var footer = new DockPanel { Margin = new(0, 14, 0, 0) };
        DockPanel.SetDock(counter, Dock.Left);
        footer.Children.Add(counter);
        footer.Children.Add(buttons);

        var content = new StackPanel();
        content.Children.Add(title);
        content.Children.Add(text);
        content.Children.Add(footer);

        var card = new Border
        {
            Width = 340,
            Padding = new(16, 14, 16, 14),
            Margin = new(8),
            CornerRadius = new(8),
            BorderThickness = new(1),
            Child = content,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.3 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");

        return card;
    }
}
