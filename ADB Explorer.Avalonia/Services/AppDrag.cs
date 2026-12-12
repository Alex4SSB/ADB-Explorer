using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>A place dragged to open elsewhere: a device's drive view, a drive, a folder, or an app page.</summary>
internal sealed record DraggedLocation(LogicalDeviceViewModel? Device, AdbLocation Location);

/// <summary>What the drags that stay in the window carry, beside the dragged files the source pane keeps.</summary>
internal static class AppDrag
{
    public static readonly DataFormat<string> TabFormat = DataFormat.CreateInProcessFormat<string>("adb-explorer-tab");

    public static readonly DataFormat<string> LocationFormat = DataFormat.CreateInProcessFormat<string>("adb-explorer-location");

    /// <summary>The tab being dragged, to reorder or to split another tab with.</summary>
    public static ExplorerPaneViewModel? Tab { get; set; }

    /// <summary>The place being dragged, which the tab strip opens in a new tab.</summary>
    public static DraggedLocation? Location { get; set; }

    /// <summary>The drag image of a drag of files or folders.</summary>
    public static DragGhost? Ghost { get; set; }

    /// <summary>
    /// Starts a drag from <paramref name="control"/> once a left press moves a few pixels. <paramref name="pressed"/> names
    /// what the press is on, or null where nothing drags; it's read at the press, as Avalonia reuses the event's object.
    /// </summary>
    public static void Attach<T>(Control control, Func<object?, T?> pressed, Action<PointerPressedEventArgs, T> start) where T : class
    {
        PointerPressedEventArgs? pending = null;
        T? subject = null;
        var origin = default(Point);

        control.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            pending = null;
            if (InAppDrag.Current is null && e.GetCurrentPoint(control).Properties.IsLeftButtonPressed && pressed(e.Source) is { } item)
            {
                subject = item;
                pending = e;
                origin = e.GetPosition(control);
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        control.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (pending is not { } press)
                return;

            if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
            {
                pending = null;
                return;
            }

            var delta = e.GetPosition(control) - origin;
            if (Math.Abs(delta.X) < 4 && Math.Abs(delta.Y) < 4)
                return;

            pending = null;
            if (subject is { } item)
                start(press, item);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        control.AddHandler(InputElement.PointerReleasedEvent, (_, _) => pending = null, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>
    /// Runs a drag of a place, which drops onto the tab strip. <paramref name="image"/> is shown while it runs, unless the
    /// drag already has one of its own (a folder's), and ended with it.
    /// </summary>
    public static async Task DragLocationAsync(Control source, PointerPressedEventArgs press, DraggedLocation location, DragGhost? image = null)
    {
        Location = location;
        DataTransfer data = new();
        data.Add(DataTransferItem.Create(LocationFormat, "location"));

        if (Ghost is null)
            Ghost = image;
        else
            image?.End();

        try
        {
            await InAppDrag.RunAsync(source, press, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally
        {
            Location = null;
            if (image is not null && ReferenceEquals(Ghost, image))
            {
                image.End();
                Ghost = null;
            }
        }
    }
}
