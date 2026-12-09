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
        File.WriteAllText(Path.Combine(config, "settings.json"), JsonSerializer.Serialize(settings ?? new Dictionary<string, object>()));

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
        _windowId ??= Run("xdotool", "search", "--onlyvisible", "--pid", $"{_process.Id}").Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (_windowId is null)
            Assert.Fail("The app's window isn't on the display");

        // No window manager on Xvfb: the window gets X focus only when given it
        Run("xdotool", "windowfocus", "--sync", _windowId);
        Run("xdotool", "key", string.Join('+', keys.Split('+').Select(FunctionKeyCode)));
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
        var number = Enumerable.Range(90, 50).First(n => !File.Exists($"/tmp/.X{n}-lock"));

        return $":{number}";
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
