using System.Runtime.InteropServices;
using System.Text;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// The X11 side of a drag that left the window: an XDND source offering only XDS (<c>XdndDirectSave0</c>), so the
/// file manager names the folder it was dropped in and the app pulls there. Runs on its own display connection and
/// thread, while the in-app drag keeps the pointer grab and reports the release.
/// </summary>
internal sealed partial class XdsDragSource : IDisposable
{
    private const int ClientMessage = 33;
    private const int SelectionRequest = 30;
    private const int SelectionNotify = 31;
    private const int PropModeReplace = 0;
    private const int XdndVersion = 5;

    private readonly nint _display;
    private readonly nint _root;
    private readonly nint _window;
    private readonly byte[] _fileName;
    private readonly Action<string> _onFolder;
    private readonly Thread _thread;
    private readonly Atoms _atoms;

    private volatile bool _active;
    private volatile bool _accepting;
    private volatile bool _dropRequested;
    private volatile bool _stop;
    private readonly TaskCompletionSource<bool> _dropped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private nint _target;
    private bool _waitingStatus;
    private bool _dropSent;

    private sealed class Atoms(nint display)
    {
        public nint Aware = XInternAtom(display, "XdndAware", false);
        public nint Selection = XInternAtom(display, "XdndSelection", false);
        public nint Enter = XInternAtom(display, "XdndEnter", false);
        public nint Position = XInternAtom(display, "XdndPosition", false);
        public nint Status = XInternAtom(display, "XdndStatus", false);
        public nint Leave = XInternAtom(display, "XdndLeave", false);
        public nint Drop = XInternAtom(display, "XdndDrop", false);
        public nint Finished = XInternAtom(display, "XdndFinished", false);
        public nint ActionCopy = XInternAtom(display, "XdndActionCopy", false);
        public nint DirectSave = XInternAtom(display, Platform.Linux.DirectSaveSupport.Marker, false);
        public nint TextPlain = XInternAtom(display, "text/plain", false);
    }

    private XdsDragSource(nint display, string fileName, Action<string> onFolder)
    {
        _display = display;
        _root = XDefaultRootWindow(display);
        _window = XCreateSimpleWindow(display, _root, -10, -10, 1, 1, 0, 0, 0);
        _atoms = new(display);
        _fileName = Encoding.UTF8.GetBytes(fileName);
        _onFolder = onFolder;

        XChangeProperty(display, _window, _atoms.DirectSave, _atoms.TextPlain, 8, PropModeReplace, _fileName, _fileName.Length);
        XSetSelectionOwner(display, _atoms.Selection, _window, 0);
        XFlush(display);

        _thread = new(Run) { IsBackground = true, Name = "XDS drag" };
        _thread.Start();
    }

    /// <summary>What the last drag out did, for the debug pipe.</summary>
    public static string LastTrace { get; private set; } = "";

    /// <summary>A source for a drag of <paramref name="fileName"/>, or null when XDS isn't usable here.</summary>
    public static XdsDragSource? TryStart(string fileName, Action<string> onFolder)
    {
        if (!OperatingSystem.IsLinux() || !Platform.Linux.DirectSaveSupport.IsSupported || fileName.Length == 0)
            return null;

        try
        {
            var display = XOpenDisplay(0);
            if (display == 0)
                return null;

            LastTrace = "started";
            return new(display, fileName, onFolder);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Whether the pointer is outside the app's window, where this source drives the drag.</summary>
    public bool Active
    {
        get => _active;
        set => _active = value;
    }

    /// <summary>Whether the window under the pointer takes the drop.</summary>
    public bool Accepting => _accepting;

    /// <summary>Drops on the current target; true once the target named a folder.</summary>
    public Task<bool> DropAsync()
    {
        _dropRequested = true;
        return _dropped.Task;
    }

    /// <summary>Ends the drag; a drop already asked for still finishes.</summary>
    public void Dispose()
    {
        if (!_dropRequested && !_dropSent)
            _stop = true;
    }

    private void Run()
    {
        var ev = new nint[24];
        var deadline = DateTime.MaxValue;
        try
        {
            while (!_stop)
            {
                while (XPending(_display) > 0)
                {
                    XNextEvent(_display, ev);
                    Handle(ev);
                }

                if (_dropSent)
                {
                    if (deadline == DateTime.MaxValue)
                        deadline = DateTime.UtcNow.AddSeconds(10);

                    if (_dropped.Task.IsCompleted || DateTime.UtcNow > deadline)
                        _stop = true;
                }
                else if (_dropRequested)
                {
                    SendDrop();
                }
                else
                {
                    Track();
                }

                Thread.Sleep(8);
            }

            if (_target != 0 && !_dropSent)
                SendClient(_target, _atoms.Leave, 0, 0, 0);
        }
        finally
        {
            _dropped.TrySetResult(false);
            XDestroyWindow(_display, _window);
            XCloseDisplay(_display);
        }
    }

    private void Track()
    {
        nint target = 0;
        int x = 0, y = 0;
        if (_active && XQueryPointer(_display, _root, out _, out _, out x, out y, out _, out _, out _))
            target = AwareWindowAt(x, y);

        if (target != _target)
        {
            if (_target != 0)
                SendClient(_target, _atoms.Leave, 0, 0, 0);

            _target = target;
            _accepting = false;
            _waitingStatus = false;
            if (target != 0)
                SendClient(target, _atoms.Enter, XdndVersion << 24, _atoms.DirectSave, 0);

            LastTrace = $"target={target:x}";
        }

        if (_target != 0 && !_waitingStatus)
        {
            SendClient(_target, _atoms.Position, 0, (x << 16) | (y & 0xFFFF), 0, _atoms.ActionCopy);
            _waitingStatus = true;
        }
    }

    // The deepest window under the point that has XdndAware, walking down from the top-level frame
    private nint AwareWindowAt(int x, int y)
    {
        var parent = _root;
        for (var depth = 0; depth < 8; depth++)
        {
            if (!XTranslateCoordinates(_display, _root, parent, x, y, out _, out _, out var child) || child == 0)
                return 0;

            if (HasAware(child))
                return child;

            parent = child;
        }

        return 0;
    }

    private bool HasAware(nint window)
    {
        if (XGetWindowProperty(_display, window, _atoms.Aware, 0, 1, false, 0, out var type, out _, out var count, out _, out var data) != 0)
            return false;

        if (data != 0)
            XFree(data);

        return type != 0 && count > 0;
    }

    private void SendDrop()
    {
        _dropRequested = false;
        if (_target == 0 || !_accepting)
        {
            LastTrace += " drop refused";
            _dropped.TrySetResult(false);
            _stop = true;
            return;
        }

        SendClient(_target, _atoms.Drop, 0, 0, 0);
        _dropSent = true;
        LastTrace += " dropped";
    }

    private void Handle(nint[] ev)
    {
        var type = (int)(ev[0] & 0xFFFFFFFF);
        if (type == ClientMessage)
        {
            var message = ev[5];
            if (message == _atoms.Status && ev[7] == _target)
            {
                _accepting = (ev[8] & 1) != 0;
                _waitingStatus = false;
            }
            else if (message == _atoms.Finished)
            {
                LastTrace += " finished";
                _dropped.TrySetResult(false);
            }
        }
        else if (type == SelectionRequest)
        {
            Answer(requestor: ev[5], selection: ev[6], target: ev[7], property: ev[8], time: ev[9]);
        }
    }

    // The target wrote the saved file's URI on our window and asks for the result: "S" for saved
    private void Answer(nint requestor, nint selection, nint target, nint property, nint time)
    {
        string? uri = null;
        if (target == _atoms.DirectSave)
            uri = ReadString(_window, _atoms.DirectSave);

        string? folder = null;
        if (uri is not null && Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
            folder = Path.GetDirectoryName(parsed.LocalPath);

        if (property == 0)
            property = target;

        if (folder is not null)
        {
            byte[] reply = "S"u8.ToArray();
            XChangeProperty(_display, requestor, property, target, 8, PropModeReplace, reply, reply.Length);
        }
        else
        {
            property = 0;
        }

        var notify = new nint[24];
        notify[0] = SelectionNotify;
        notify[4] = requestor;
        notify[5] = selection;
        notify[6] = target;
        notify[7] = property;
        notify[8] = time;
        XSendEvent(_display, requestor, false, 0, notify);
        XFlush(_display);

        LastTrace += $" uri={uri} folder={folder}";
        if (folder is not null)
        {
            _onFolder(folder);
            _dropped.TrySetResult(true);
        }
    }

    private string? ReadString(nint window, nint property)
    {
        if (XGetWindowProperty(_display, window, property, 0, 4096, false, 0, out _, out var format, out var count, out _, out var data) != 0 || data == 0)
            return null;

        try
        {
            return format == 8 && count > 0 ? Marshal.PtrToStringUTF8(data, (int)count) : null;
        }
        finally
        {
            XFree(data);
        }
    }

    private void SendClient(nint window, nint message, nint l1, nint l2, nint l3, nint l4 = 0)
    {
        var ev = new nint[24];
        ev[0] = ClientMessage;
        ev[4] = window;
        ev[5] = message;
        ev[6] = 32;
        ev[7] = _window;
        ev[8] = l1;
        ev[9] = l2;
        ev[10] = l3;
        ev[11] = l4;
        XSendEvent(_display, window, false, 0, ev);
        XFlush(_display);
    }

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial nint XCreateSimpleWindow(nint display, nint parent, int x, int y, uint width, uint height, uint border, nint borderPixel, nint background);

    [LibraryImport("libX11.so.6")]
    private static partial int XDestroyWindow(nint display, nint window);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, byte[] data, int count);

    [LibraryImport("libX11.so.6")]
    private static partial int XGetWindowProperty(nint display, nint window, nint property, nint offset, nint length, [MarshalAs(UnmanagedType.Bool)] bool delete,
        nint reqType, out nint actualType, out int actualFormat, out nint count, out nint bytesAfter, out nint data);

    [LibraryImport("libX11.so.6")]
    private static partial int XFree(nint data);

    [LibraryImport("libX11.so.6")]
    private static partial int XSetSelectionOwner(nint display, nint selection, nint owner, nint time);

    [LibraryImport("libX11.so.6")]
    private static partial int XSendEvent(nint display, nint window, [MarshalAs(UnmanagedType.Bool)] bool propagate, nint mask, nint[] ev);

    [LibraryImport("libX11.so.6")]
    private static partial int XPending(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XNextEvent(nint display, nint[] ev);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);

    [LibraryImport("libX11.so.6")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool XQueryPointer(nint display, nint window, out nint root, out nint child, out int rootX, out int rootY, out int winX, out int winY, out uint mask);

    [LibraryImport("libX11.so.6")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool XTranslateCoordinates(nint display, nint src, nint dest, int x, int y, out int destX, out int destY, out nint child);
}
