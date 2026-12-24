using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Platform.Linux;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Path = Avalonia.Controls.Shapes.Path;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow
{
    /// <summary>GNOME's corner radius for windows that aren't maximized.</summary>
    private const double WindowCornerRadius = 12;

    /// <summary>Room around the frame for its shadow, which also takes resize drags, as in GTK.</summary>
    private const double ShadowExtent = 24;

    /// <summary>No shadow, nor rounded corners, where the window manager would count them as part of the window.</summary>
    private static readonly double FrameExtent = X11FrameExtents.IsHonored ? ShadowExtent : 0;

    private static readonly BoxShadows FrameShadow = BoxShadows.Parse("0 3 12 1 #59000000, 0 0 0 1 #1A000000");

    private Border? _windowFrame;

    private Border? _frameShadow;

    private Panel? _windowHost;

    /// <summary>A header bar press that becomes a window move once the pointer travels.</summary>
    private PointerPressedEventArgs? _pendingMove;

    private Point _pendingMoveStart;

    private Button? _maximizeButton;

    private void InitializeHeaderBar()
    {
        if (!OperatingSystem.IsLinux())
            return;

        WindowDecorations = WindowDecorations.None;
        HeaderBar.IsVisible = true;

        // A transparent window lets the frame round its top corners, as GNOME windows do
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        // Window = shadow margin around the frame; the grips span the margin, outside the clipped frame
        var content = (Panel)Content!;
        Content = null;
        content.Children.Remove(ResizeGrips);

        _frameShadow = new Border { BoxShadow = FrameShadow, Background = Brushes.Black };
        _windowFrame = new Border { ClipToBounds = true, Child = content };
        _windowHost = new Panel { Children = { _frameShadow, _windowFrame } };
        Content = new Panel { Children = { _windowHost, ResizeGrips } };

        MoveTabsIntoHeaderBar();

        HeaderBar.PointerPressed += OnHeaderBarPointerPressed;
        HeaderBar.PointerMoved += OnHeaderBarPointerMoved;
        HeaderBar.PointerReleased += OnHeaderBarPointerReleased;
        Opened += (_, _) => UpdateWindowFrame();

        BuildHeaderButtons();
        InitializeResizeGrips();
        UpdateWindowFrame();

        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
                UpdateWindowFrame();
        };

        LinuxLook.Changed += BuildHeaderButtons;
        Closed += (_, _) => LinuxLook.Changed -= BuildHeaderButtons;
    }

    /// <summary>The tabs take the title's place; the active one, in the navigation row's color, runs into that row.</summary>
    private void MoveTabsIntoHeaderBar()
    {
        if (TabStrip.Parent is not Panel strip)
            return;

        strip.Children.Remove(TabStrip);
        HeaderTabsHost.Children.Add(TabStrip);
        TabStrip.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
        ((Control)TabStrip.Child!).Margin = default;
        HeaderBar.BorderThickness = default;
        HeaderTitle.IsVisible = false;
    }

    private void UpdateWindowFrame()
    {
        var normal = WindowState is WindowState.Normal && X11FrameExtents.IsHonored;
        var radius = normal ? WindowCornerRadius : 0;
        var extent = normal ? ShadowExtent : 0;

        if (_windowFrame is not null && _frameShadow is not null && _windowHost is not null)
        {
            _windowFrame.CornerRadius = new CornerRadius(radius);
            _frameShadow.CornerRadius = new CornerRadius(radius);
            _frameShadow.IsVisible = normal;
            _windowHost.Margin = new Thickness(extent);
        }

        var pixels = (int)Math.Round(extent * RenderScaling);
        X11FrameExtents.Set(TryGetPlatformHandle()?.Handle ?? 0, pixels, pixels, pixels, pixels);

        if (_maximizeButton is not null)
            _maximizeButton.Content = CreateGlyph(WindowState is WindowState.Maximized ? "window-restore" : "window-maximize");
    }

    private void BuildHeaderButtons()
    {
        HeaderLeftButtons.Children.Clear();
        HeaderRightButtons.Children.Clear();
        _maximizeButton = null;

        var (left, right) = DesktopAppearance.ParseButtonLayout(LinuxLook.Appearance.ButtonLayout);
        AddHeaderButtons(HeaderLeftButtons, left);
        AddHeaderButtons(HeaderRightButtons, right);
        UpdateWindowFrame();
    }

    private void AddHeaderButtons(Panel panel, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            panel.Children.Add(CreateHeaderButton(name));
        }
    }

    /// <summary>A round libadwaita-style window button showing the icon theme's symbolic glyph.</summary>
    private Button CreateHeaderButton(string name)
    {
        var button = new Button
        {
            Content = CreateGlyph($"window-{name}"),
            Classes = { "headerButton" },
        };

        button.Click += (_, _) =>
        {
            switch (name)
            {
                case "minimize":
                    WindowState = WindowState.Minimized;
                    break;
                case "maximize":
                    ToggleMaximized();
                    break;
                default:
                    Close();
                    break;
            }
        };

        if (name == "maximize")
            _maximizeButton = button;

        return button;
    }

    /// <summary>The theme's <c>-symbolic</c> icon, recolored with the text color; Yaru's shapes if the theme has none.</summary>
    private static Control CreateGlyph(string iconName)
    {
        var icon = SymbolicIcon.Find(LinuxLook.Appearance.IconTheme, $"{iconName}-symbolic") ?? FallbackIcon(iconName);
        var canvas = new Canvas { Width = icon.Width, Height = icon.Height };

        foreach (var shape in icon.Paths)
        {
            var path = new Path { Data = Geometry.Parse(shape.Data), Opacity = shape.Opacity };
            path.Bind(Path.FillProperty, path.GetObservable(TextElement.ForegroundProperty));
            canvas.Children.Add(path);
        }

        return new Viewbox { Width = 16, Height = 16, Child = canvas };
    }

    private static SymbolicIcon FallbackIcon(string iconName) => new(16, 16, iconName switch
    {
        "window-minimize" => [new("m4 10v1h8v-1z", 1)],
        "window-maximize" => [new("M4 4v8h8V4zm1 1h6v6H5z", 1)],
        "window-restore" => [new("m4 6v6h6v-6zm1 1h4v4h-4z", 1), new("m6 4v1h5v5h1v-6z", 0.5)],
        _ => [new("M4.795 3.912l-.883.883L7.117 8 3.912 11.205l.883.883L8 8.883l3.205 3.205.883-.883L8.883 8l3.205-3.205-.883-.883L8 7.117z", 1)],
    });

    private void ToggleMaximized()
        => WindowState = WindowState is WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private static bool IsFreeHeaderSpace(object? source)
        => source is not Visual visual
        || (visual.FindAncestorOfType<Button>(includeSelf: true) is null && visual.FindAncestorOfType<ListBoxItem>(includeSelf: true) is null);

    // The window manager's own window menu on the free space, as on a system title bar
    private void OnHeaderBarPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _pendingMove = null;
        if (e.InitialPressMouseButton is not MouseButton.Right || !IsFreeHeaderSpace(e.Source))
            return;

        e.Handled = X11WindowMenu.Show(this, this.PointToScreen(e.GetPosition(this)));
    }

    private void OnHeaderBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsFreeHeaderSpace(e.Source))
            return;

        if (!e.GetCurrentPoint(HeaderBar).Properties.IsLeftButtonPressed)
            return;

        // Moving at once would hand the pointer to the window manager and swallow a quick second tap
        if (e.ClickCount == 2)
        {
            _pendingMove = null;
            ToggleMaximized();
        }
        else
        {
            _pendingMove = e;
            _pendingMoveStart = e.GetPosition(this);
        }

        e.Handled = true;
    }

    private void OnHeaderBarPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pendingMove is not { } press)
            return;

        var delta = e.GetPosition(this) - _pendingMoveStart;
        if (Math.Abs(delta.X) < 4 && Math.Abs(delta.Y) < 4)
            return;

        _pendingMove = null;
        BeginMoveDrag(press);
    }
}
