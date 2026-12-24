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

    private const nint XA_ATOM = 4;

    private const int ShapeInput = 2;

    private static nint _display;

    private static readonly Lazy<bool> _isHonored = new(ReadIsHonored);

    /// <summary>
    /// Whether the window manager leaves the extents out of a window's size, as GTK checks. One that doesn't, such as
    /// Hyprland's, shows the shadow's room as an empty margin, so nothing is drawn there.
    /// </summary>
    public static bool IsHonored => _isHonored.Value;

    private static bool ReadIsHonored()
    {
        if (!OperatingSystem.IsLinux())
            return false;

        try
        {
            if (_display == 0)
                _display = XOpenDisplay(0);

            if (_display == 0)
                return false;

            var supported = XInternAtom(_display, "_NET_SUPPORTED", false);
            var extents = XInternAtom(_display, "_GTK_FRAME_EXTENTS", false);
            var status = XGetWindowProperty(_display, XDefaultRootWindow(_display), supported, 0, 4096, false, XA_ATOM,
                out _, out var format, out var count, out _, out var data);

            if (status != 0 || data == 0)
                return false;

            var atoms = new nint[format == 32 ? (int)count : 0];
            Marshal.Copy(data, atoms, 0, atoms.Length);
            XFree(data);

            return atoms.Contains(extents);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not an X11 session
            return false;
        }
    }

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

    /// <summary>Gives the window an empty input shape, so the pointer, and a drag looking for its target, find what's under it.</summary>
    public static void LetInputThrough(nint window)
    {
        if (window == 0 || !OperatingSystem.IsLinux())
            return;

        try
        {
            if (_display == 0)
                _display = XOpenDisplay(0);

            if (_display == 0)
                return;

            var empty = XFixesCreateRegion(_display, 0, 0);
            XFixesSetWindowShapeRegion(_display, window, ShapeInput, 0, 0, empty);
            XFixesDestroyRegion(_display, empty);
            XFlush(_display);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not an X11 session
        }
    }

    [LibraryImport("libXfixes.so.3")]
    private static partial nint XFixesCreateRegion(nint display, nint rectangles, int count);

    [LibraryImport("libXfixes.so.3")]
    private static partial void XFixesSetWindowShapeRegion(nint display, nint window, int shape, int x, int y, nint region);

    [LibraryImport("libXfixes.so.3")]
    private static partial void XFixesDestroyRegion(nint display, nint region);

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    // Format-32 properties are passed as C longs, which are pointer-sized on Linux
    [LibraryImport("libX11.so.6")]
    private static partial int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, nint[] data, int count);

    [LibraryImport("libX11.so.6")]
    private static partial int XGetWindowProperty(nint display, nint window, nint property, nint offset, nint length,
        [MarshalAs(UnmanagedType.Bool)] bool delete, nint type, out nint actualType, out int format, out nint count, out nint bytesAfter, out nint data);

    [LibraryImport("libX11.so.6")]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XFree(nint data);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);
}
