using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Asks the window manager for its own window menu, as GTK apps do on a right click in their title bar.</summary>
internal static partial class X11WindowMenu
{
    private const int ClientMessage = 33;
    private const long SubstructureNotifyMask = 1L << 19;
    private const long SubstructureRedirectMask = 1L << 20;

    /// <summary>The first XI2 master pointer, which window managers expect in the request.</summary>
    private const long MasterPointer = 2;

    /// <returns>False where there's no X11 window to show it for.</returns>
    public static bool Show(Window window, PixelPoint screenPoint)
    {
        if (!OperatingSystem.IsLinux() || window.TryGetPlatformHandle() is not { HandleDescriptor: "XID" } handle)
            return false;

        try
        {
            var display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero)
                return false;

            try
            {
                // An XClientMessageEvent in an XEvent-sized buffer: type, display, window, message type, format, data.l[0..2]
                var buffer = new byte[192];
                BitConverter.TryWriteBytes(buffer.AsSpan(0), ClientMessage);
                BitConverter.TryWriteBytes(buffer.AsSpan(16), 1);
                BitConverter.TryWriteBytes(buffer.AsSpan(24), (long)display);
                BitConverter.TryWriteBytes(buffer.AsSpan(32), (long)handle.Handle);
                BitConverter.TryWriteBytes(buffer.AsSpan(40), (long)XInternAtom(display, "_GTK_SHOW_WINDOW_MENU", false));
                BitConverter.TryWriteBytes(buffer.AsSpan(48), 32);
                BitConverter.TryWriteBytes(buffer.AsSpan(56), MasterPointer);
                BitConverter.TryWriteBytes(buffer.AsSpan(64), (long)screenPoint.X);
                BitConverter.TryWriteBytes(buffer.AsSpan(72), (long)screenPoint.Y);

                XSendEvent(display, XDefaultRootWindow(display), false, (IntPtr)(SubstructureNotifyMask | SubstructureRedirectMask), buffer);
                XFlush(display);

                return true;
            }
            finally
            {
                XCloseDisplay(display);
            }
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial IntPtr XOpenDisplay(IntPtr name);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(IntPtr display);

    [LibraryImport("libX11.so.6")]
    private static partial IntPtr XDefaultRootWindow(IntPtr display);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr XInternAtom(IntPtr display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial int XSendEvent(IntPtr display, IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool propagate, IntPtr eventMask, byte[] xevent);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(IntPtr display);
}
