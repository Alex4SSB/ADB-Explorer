using System.Runtime.InteropServices;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Tells the window manager how much of an X11 window is client-drawn shadow (<c>_GTK_FRAME_EXTENTS</c>),
/// so maximizing, tiling and snapping use the visible frame, as they do for GTK windows.
/// </summary>
internal static partial class X11FrameExtents
{
    private const int PropModeReplace = 0;

    private const nint XA_CARDINAL = 6;

    private static nint _display;

    /// <summary>Sets the extents in device pixels; all zero removes the shadow area.</summary>
    public static void Set(nint window, int left, int right, int top, int bottom)
    {
        if (window == 0 || !OperatingSystem.IsLinux())
            return;

        try
        {
            if (_display == 0)
                _display = XOpenDisplay(0);

            if (_display == 0)
                return;

            var atom = XInternAtom(_display, "_GTK_FRAME_EXTENTS", false);
            nint[] values = [left, right, top, bottom];
            XChangeProperty(_display, window, atom, XA_CARDINAL, 32, PropModeReplace, values, values.Length);
            XFlush(_display);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not an X11 session
        }
    }

    /// <summary>
    /// Sets the window's <c>_NET_WM_ICON</c> to every size of the icon, so the taskbar and switcher pick the art
    /// drawn for their size; Avalonia passes a single bitmap, which they scale down.
    /// </summary>
    public static void SetIcon(nint window, nint[] netWmIcon)
    {
        if (window == 0 || netWmIcon.Length == 0 || !OperatingSystem.IsLinux())
            return;

        try
        {
            if (_display == 0)
                _display = XOpenDisplay(0);

            if (_display == 0)
                return;

            var atom = XInternAtom(_display, "_NET_WM_ICON", false);
            XChangeProperty(_display, window, atom, XA_CARDINAL, 32, PropModeReplace, netWmIcon, netWmIcon.Length);
            XFlush(_display);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not an X11 session
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    // Format-32 properties are passed as C longs, which are pointer-sized on Linux
    [LibraryImport("libX11.so.6")]
    private static partial int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, nint[] data, int count);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);
}
