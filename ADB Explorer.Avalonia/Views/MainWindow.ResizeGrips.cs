using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow
{
    /// <summary>The shadow margin plus a few pixels into the frame.</summary>
    private static readonly double GripThickness = FrameExtent + 4;

    private static readonly double CornerGripSize = FrameExtent + 12;

    /// <summary>Thin edges and corners that resize the window; the system frame that would do it is off.</summary>
    private void InitializeResizeGrips()
    {
        AddGrip(WindowEdge.North, HorizontalAlignment.Stretch, VerticalAlignment.Top, StandardCursorType.TopSide);
        AddGrip(WindowEdge.South, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, StandardCursorType.BottomSide);
        AddGrip(WindowEdge.West, HorizontalAlignment.Left, VerticalAlignment.Stretch, StandardCursorType.LeftSide);
        AddGrip(WindowEdge.East, HorizontalAlignment.Right, VerticalAlignment.Stretch, StandardCursorType.RightSide);
        AddGrip(WindowEdge.NorthWest, HorizontalAlignment.Left, VerticalAlignment.Top, StandardCursorType.TopLeftCorner);
        AddGrip(WindowEdge.NorthEast, HorizontalAlignment.Right, VerticalAlignment.Top, StandardCursorType.TopRightCorner);
        AddGrip(WindowEdge.SouthWest, HorizontalAlignment.Left, VerticalAlignment.Bottom, StandardCursorType.BottomLeftCorner);
        AddGrip(WindowEdge.SouthEast, HorizontalAlignment.Right, VerticalAlignment.Bottom, StandardCursorType.BottomRightCorner);

        UpdateResizeGrips();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
                UpdateResizeGrips();
        };
    }

    private void UpdateResizeGrips()
        => ResizeGrips.IsVisible = HeaderBar.IsVisible && WindowState is WindowState.Normal;

    private void AddGrip(WindowEdge edge, HorizontalAlignment horizontal, VerticalAlignment vertical, StandardCursorType cursor)
    {
        var isCorner = edge is WindowEdge.NorthWest or WindowEdge.NorthEast or WindowEdge.SouthWest or WindowEdge.SouthEast;
        var grip = new Border
        {
            // Hit-testable but invisible
            Background = Brushes.Transparent,
            HorizontalAlignment = horizontal,
            VerticalAlignment = vertical,
            Cursor = new Cursor(cursor),
        };

        if (isCorner)
        {
            grip.Width = CornerGripSize;
            grip.Height = CornerGripSize;
        }
        else if (horizontal is HorizontalAlignment.Stretch)
            grip.Height = GripThickness;
        else
            grip.Width = GripThickness;

        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
                return;

            BeginResizeDrag(edge, e);
            e.Handled = true;
        };

        ResizeGrips.Children.Add(grip);
    }
}
