using System.Runtime.InteropServices;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Raises <see cref="Changed"/> whenever any app takes the X11 clipboard, as the Windows app's clipboard listener does,
/// through XFixes on its own display connection and thread.
/// </summary>
internal static partial class X11ClipboardWatcher
{
    private const nint SetSelectionOwnerNotifyMask = 1;

    private static Thread? _thread;

    /// <summary>Raised on a pool thread after the clipboard's owner changed.</summary>
    public static event Action? Changed;

    /// <summary>Starts watching, once; does nothing off X11.</summary>
    public static void Start()
    {
        if (_thread is not null || !OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            return;

        _thread = new(Run) { IsBackground = true, Name = "Clipboard watcher" };
        _thread.Start();
    }

    private static void Run()
    {
        try
        {
            var display = XOpenDisplay(0);
            if (display == 0)
                return;

            if (!XFixesQueryExtension(display, out var eventBase, out _))
            {
                XCloseDisplay(display);
                return;
            }

            var clipboard = XInternAtom(display, "CLIPBOARD", false);
            XFixesSelectSelectionInput(display, XDefaultRootWindow(display), clipboard, SetSelectionOwnerNotifyMask);
            XFlush(display);

            // XFixesSelectionNotify is the extension's first event
            var ev = new nint[24];
            while (true)
            {
                XNextEvent(display, ev);
                if ((int)(ev[0] & 0xFFFFFFFF) == eventBase)
                    Changed?.Invoke();
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // No X11 or no XFixes: the clipboard is still read when the window is activated
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XNextEvent(nint display, nint[] ev);

    [LibraryImport("libXfixes.so.3")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool XFixesQueryExtension(nint display, out int eventBase, out int errorBase);

    [LibraryImport("libXfixes.so.3")]
    private static partial void XFixesSelectSelectionInput(nint display, nint window, nint selection, nint eventMask);
}
