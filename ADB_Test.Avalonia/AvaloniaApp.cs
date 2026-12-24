using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace ADB_Test.Avalonia;

/// <summary>
/// The Debug build of the Avalonia app on a private Xvfb display, with its own settings and cache folders,
/// driven through its debug pipe (<c>Services/DebugControl.cs</c>); keys are real X input from xdotool.
/// Nothing shows on the user's screen, and the user's settings are left alone.
/// </summary>
public sealed class AvaloniaApp : IDisposable
{
    private static readonly TimeSpan PipeTimeout = TimeSpan.FromSeconds(30);

    private readonly Process _xvfb;
    private readonly Process _process;
    private readonly NamedPipeClientStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly string _display;
    private string? _windowId;

    public string DataFolder { get; }

    private AvaloniaApp(Process xvfb, Process process, NamedPipeClientStream pipe, string display, string dataFolder)
    {
        _xvfb = xvfb;
        _process = process;
        _pipe = pipe;
        _reader = new(pipe);
        _writer = new(pipe) { AutoFlush = true };
        _display = display;
        DataFolder = dataFolder;
    }

    /// <summary>Starts Xvfb and the app; skips the test off Linux, without Xvfb or xdotool, or without the Debug build.</summary>
    public static AvaloniaApp Start(IReadOnlyDictionary<string, object>? settings = null)
    {
        if (!OperatingSystem.IsLinux())
            Assert.Inconclusive("The Avalonia UI tests run on Linux.");

        foreach (var tool in new[] { "Xvfb", "xdotool" })
        {
            if (Which(tool) is null)
                Assert.Inconclusive($"Install {tool} to run the Avalonia UI tests.");
        }

        var dll = FindDll();
        if (dll is null)
            Assert.Inconclusive("Build ADB Explorer.Avalonia in Debug first.");

        var dataFolder = Directory.CreateTempSubdirectory("adbx-ui-test-").FullName;
        var config = Path.Combine(dataFolder, "config", "adb-explorer");
        Directory.CreateDirectory(config);

        // The adb server is shared with whatever else uses the phone
        var allSettings = new Dictionary<string, object>(settings ?? new Dictionary<string, object>());
        allSettings.TryAdd("KillAdbOnExit", false);
        File.WriteAllText(Path.Combine(config, "settings.json"), JsonSerializer.Serialize(allSettings));

        var display = FreeDisplay();
        var xvfb = Process.Start(new ProcessStartInfo("Xvfb", [display, "-screen", "0", "1400x900x24", "-nolisten", "tcp"])
        {
            UseShellExecute = false,
            RedirectStandardError = true,
        })!;

        var info = new ProcessStartInfo("dotnet", [dll!])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(dll),
        };

        info.Environment["DISPLAY"] = display;
        info.Environment["GDK_BACKEND"] = "x11";
        info.Environment["XDG_CONFIG_HOME"] = Path.Combine(dataFolder, "config");
        info.Environment["XDG_CACHE_HOME"] = Path.Combine(dataFolder, "cache");

        // The session bus would send pickers and desktop settings to the user's screen
        info.Environment.Remove("DBUS_SESSION_BUS_ADDRESS");

        WaitForDisplay(display);
        var process = Process.Start(info)!;

        // A crash's stack goes to stderr, kept where a failed run can be read
        var log = Path.Combine(Path.GetTempPath(), "adbx-ui-app.log");
        File.WriteAllText(log, "");
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                File.AppendAllText(log, e.Data + "\n");
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var pipe = new NamedPipeClientStream(".", $"adbx-debug-{process.Id}", PipeDirection.InOut);
        try
        {
            pipe.Connect(PipeTimeout);
        }
        catch
        {
            pipe.Dispose();
            process.Kill(entireProcessTree: true);
            xvfb.Kill();
            throw;
        }

        return new(xvfb, process, pipe, display, dataFolder);
    }

    /// <summary>Sends one command and returns its reply line.</summary>
    public string Send(string command)
    {
        _writer.WriteLine(command);
        return _reader.ReadLine() ?? "error: the app closed the pipe";
    }

    /// <summary>Repeats <paramref name="command"/> until its reply passes <paramref name="accept"/>; returns the last reply.</summary>
    public string SendUntil(string command, Func<string, bool> accept, TimeSpan timeout)
    {
        var reply = Send(command);
        var deadline = DateTime.UtcNow + timeout;

        while (!accept(reply) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            reply = Send(command);
        }

        return reply;
    }

    /// <summary>Presses keys as xdotool names them (ctrl+a, alt+Up, BackSpace) in the app's window.</summary>
    public void Key(string keys)
    {
        // No window manager on Xvfb: the window gets X focus only when given it
        Run("xdotool", "windowfocus", "--sync", WindowId());
        Run("xdotool", "key", string.Join('+', keys.Split('+').Select(FunctionKeyCode)));
    }

    /// <summary>Types text into the app's focused control, as the keyboard would.</summary>
    public void Type(string text)
    {
        Run("xdotool", "windowfocus", "--sync", WindowId());
        Run("xdotool", "type", "--delay", "30", text);
    }

    /// <summary>Clicks a button (1 left, 8 back, 9 forward) at a point of the app's window, in its own coordinates.</summary>
    public void Click(int x, int y, int button = 1)
    {
        var window = WindowId();
        Run("xdotool", "windowfocus", "--sync", window);
        Run("xdotool", "mousemove", "--window", window, $"{x}", $"{y}");
        Run("xdotool", "click", $"{button}");
    }

    /// <summary>Moves the pointer to a point of the app's window, in its own coordinates, without clicking.</summary>
    public void Move(int x, int y) => Run("xdotool", "mousemove", "--window", WindowId(), $"{x}", $"{y}");

    /// <summary>Drags with the left button between two points of the app's window, in steps as a hand would.</summary>
    /// <summary>Clicks a button where the pointer is, without moving it: a press during a drag.</summary>
    public void ClickHere(int button) => Run("xdotool", "click", $"{button}");

    public void Drag(int fromX, int fromY, int toX, int toY, Action? whileHeld = null)
    {
        var window = WindowId();
        Run("xdotool", "windowfocus", "--sync", window);
        Run("xdotool", "mousemove", "--window", window, $"{fromX}", $"{fromY}");
        Run("xdotool", "mousedown", "1");
        for (var step = 1; step <= 8; step++)
        {
            Run("xdotool", "mousemove", "--window", window, $"{fromX + (toX - fromX) * step / 8}", $"{fromY + (toY - fromY) * step / 8}");
            Thread.Sleep(30);
        }

        Thread.Sleep(100);
        whileHeld?.Invoke();
        Run("xdotool", "mouseup", "1");
    }

    /// <summary>An X property of the app's window as <c>xprop</c> prints it; empty without xprop.</summary>
    public string WindowProperty(string name)
    {
        try
        {
            return Run("xprop", "-id", WindowId(), name);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    private string WindowId()
    {
        _windowId ??= Run("xdotool", "search", "--onlyvisible", "--pid", $"{_process.Id}").Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (_windowId is null)
            Assert.Fail("The app's window isn't on the display");

        return _windowId!;
    }

    // xdotool sends F1-F12 by name with Alt held (the keymap's console-switch level), so they go by keycode
    private static string FunctionKeyCode(string key)
    {
        if (key.Length < 2 || key[0] != 'F' || !int.TryParse(key[1..], out var number) || number is < 1 or > 12)
            return key;

        return $"{(number <= 10 ? 66 + number : 84 + number)}";
    }

    public void Dispose()
    {
        _pipe.Dispose();

        if (!_process.HasExited)
            _process.Kill(entireProcessTree: true);

        _process.WaitForExit();
        _process.Dispose();

        if (!_xvfb.HasExited)
            _xvfb.Kill();

        _xvfb.WaitForExit();
        _xvfb.Dispose();

        try
        {
            Directory.Delete(DataFolder, true);
        }
        catch (IOException)
        {
            // A thumbnail file still held by an exiting thread; the temp folder cleanup gets it later
        }
    }

    /// <summary>Starts another program on the test display, with its own data folders; the caller kills it.</summary>
    public Process StartOnDisplay(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment["DISPLAY"] = _display;
        info.Environment["GDK_BACKEND"] = "x11";
        info.Environment["XDG_CONFIG_HOME"] = Path.Combine(DataFolder, "other-config");
        info.Environment["XDG_CACHE_HOME"] = Path.Combine(DataFolder, "other-cache");
        info.Environment.Remove("DBUS_SESSION_BUS_ADDRESS");

        return Process.Start(info)!;
    }

    /// <summary>A visible window of the given class, waited for; null if none showed.</summary>
    public string? WindowOfClass(string className, TimeSpan timeout)
    {
        for (var wait = Stopwatch.StartNew(); wait.Elapsed < timeout; Thread.Sleep(200))
        {
            if (Run("xdotool", "search", "--onlyvisible", "--class", className).Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() is { } id)
                return id;
        }

        return null;
    }

    /// <summary>A window's title, by id.</summary>
    public string WindowName(string window) => Run("xdotool", "getwindowname", window).Trim();

    /// <summary>Moves and sizes a window by id; null for the app's own.</summary>
    public void Place(string? window, int x, int y, int width, int height)
    {
        window ??= WindowId();
        Run("xdotool", "windowsize", "--sync", window, $"{width}", $"{height}");
        Run("xdotool", "windowmove", "--sync", window, $"{x}", $"{y}");
    }

    /// <summary>Drags from a point of the app's window to a point of the screen, out of the window.</summary>
    public void DragOut(int fromX, int fromY, int toScreenX, int toScreenY)
    {
        var window = WindowId();
        Run("xdotool", "windowfocus", "--sync", window);
        Run("xdotool", "mousemove", "--window", window, $"{fromX}", $"{fromY}");
        Run("xdotool", "mousedown", "1");
        Run("xdotool", "mousemove", "--window", window, $"{fromX + 20}", $"{fromY + 5}");
        Thread.Sleep(100);
        var (left, top) = ScreenOrigin();
        var startX = left + fromX + 20;
        var startY = top + fromY + 5;
        for (var step = 1; step <= 12; step++)
        {
            Run("xdotool", "mousemove", $"{startX + (toScreenX - startX) * step / 12}", $"{startY + (toScreenY - startY) * step / 12}");
            Thread.Sleep(60);
        }

        // Wiggle so the target answers a position at its final place
        Thread.Sleep(300);
        Run("xdotool", "mousemove", $"{toScreenX + 2}", $"{toScreenY}");
        Thread.Sleep(300);
        Run("xdotool", "mousemove", $"{toScreenX}", $"{toScreenY}");
        Thread.Sleep(300);
        Run("xdotool", "mouseup", "1");
    }

    /// <summary>Where the app's window is on the screen.</summary>
    public (int X, int Y) ScreenOrigin()
    {
        var (x, y, _) = ScreenBounds();

        return (x, y);
    }

    /// <summary>Where the app's window is on the screen, and how wide.</summary>
    public (int X, int Y, int Width) ScreenBounds()
    {
        var geometry = Run("xdotool", "getwindowgeometry", "--shell", WindowId()).Split('\n');
        int value(string name) => int.Parse(geometry.First(l => l.StartsWith(name, StringComparison.Ordinal))[name.Length..], CultureInfo.InvariantCulture);

        return (value("X="), value("Y="), value("WIDTH="));
    }

    /// <summary>Focuses a window by id and sends it keys.</summary>
    public void KeyTo(string window, string keys)
    {
        Run("xdotool", "windowfocus", "--sync", window);
        Thread.Sleep(200);
        Run("xdotool", "key", "--clearmodifiers", keys);
    }

    /// <summary>Drags with the left button between two points of the screen, in steps as a hand would.</summary>
    public void DragScreen(int fromX, int fromY, int toX, int toY)
    {
        Run("xdotool", "mousemove", $"{fromX}", $"{fromY}");
        Run("xdotool", "mousedown", "1");
        for (var step = 1; step <= 12; step++)
        {
            Run("xdotool", "mousemove", $"{fromX + (toX - fromX) * step / 12}", $"{fromY + (toY - fromY) * step / 12}");
            Thread.Sleep(60);
        }

        Thread.Sleep(300);
        Run("xdotool", "mousemove", $"{toX + 2}", $"{toY}");
        Thread.Sleep(300);
        Run("xdotool", "mousemove", $"{toX}", $"{toY}");
        Thread.Sleep(300);
        Run("xdotool", "mouseup", "1");
    }

    /// <summary>The screen as a PNG in <paramref name="path"/>, when ImageMagick's import or xwd is there; for failed runs.</summary>
    public void Screenshot(string path)
    {
        try
        {
            Run("sh", "-c", $"xwd -root -silent > '{path}.xwd' 2>/dev/null || import -window root '{path}'");
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private string Run(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment["DISPLAY"] = _display;

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return output;
    }

    private static string? FindDll()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var bin = Path.Combine(dir.FullName, "ADB Explorer.Avalonia", "bin", "Debug");
            if (Directory.Exists(bin))
                return Directory.EnumerateFiles(bin, "adb-explorer.dll", SearchOption.AllDirectories).FirstOrDefault();
        }

        return null;
    }

    private static string FreeDisplay()
    {
        var number = Enumerable.Range(90, 50).First(IsDisplayFree);

        return $":{number}";
    }

    /// <summary>Free, or locked by an Xvfb that's gone (a killed run leaves its lock), whose lock is then removed.</summary>
    private static bool IsDisplayFree(int number)
    {
        var lockFile = $"/tmp/.X{number}-lock";
        if (!File.Exists(lockFile))
            return true;

        if (!int.TryParse(File.ReadAllText(lockFile).Trim(), out var pid) || Directory.Exists($"/proc/{pid}"))
            return false;

        try
        {
            File.Delete(lockFile);
            File.Delete($"/tmp/.X11-unix/X{number}");
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        return true;
    }

    // Xvfb takes a moment to accept clients
    private static void WaitForDisplay(string display)
    {
        var socket = $"/tmp/.X11-unix/X{display.TrimStart(':')}";
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);

        while (!File.Exists(socket) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(100);
        }
    }

    private static string? Which(string tool)
        => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
            .Select(dir => Path.Combine(dir, tool))
            .FirstOrDefault(File.Exists);
}
