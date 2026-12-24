#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace ADB_Test;

/// <summary>
/// The Debug build of the WPF app in its own scratch data folder, driven through its debug pipe
/// (<c>Services/DebugControl.cs</c>). It runs on a hidden desktop of its own, where its window is in the foreground
/// and takes keyboard focus as on screen, while the user's desktop and keyboard are left alone. It inherits the test's adb server port.
/// </summary>
public sealed class DebugApp : IDisposable
{
    private static readonly TimeSpan PipeTimeout = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly IntPtr _desktop;
    private readonly NamedPipeClientStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;

    public string DataFolder { get; }

    private string _desktopName = "";

    /// <summary>Starts another program on the app's hidden desktop, so its windows (such as the shell's copy progress) stay off screen.</summary>
    public Process StartOnDesktop(string exe, string arguments) => StartOnDesktop(exe, arguments, $@"WinSta0\{_desktopName}");

    private DebugApp(Process process, IntPtr desktop, NamedPipeClientStream pipe, string dataFolder)
    {
        _process = process;
        _desktop = desktop;
        _pipe = pipe;
        _reader = new(pipe);
        _writer = new(pipe) { AutoFlush = true };
        DataFolder = dataFolder;
    }

    /// <summary>Starts the app with <paramref name="adb"/> and thumbnails on; skips the test when the Debug build is missing.</summary>
    public static DebugApp Start(string adb, IReadOnlyDictionary<string, object>? extraSettings = null)
    {
        var exe = FindExe();
        if (exe is null)
            Assert.Inconclusive("Build the ADB Explorer project in Debug first.");

        var dataFolder = Path.Combine(Path.GetTempPath(), $"adbx-ui-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dataFolder);

        Dictionary<string, object> settings = new()
        {
            ["ManualAdbPath"] = adb,
            ["ThumbsMode"] = 3,
            // KB; lets photos stand in for thumbnails Android hasn't made yet
            ["MaxCustomThumbWeight"] = 4096,
            ["KillAdbOnExit"] = false,
            ["CheckForUpdates"] = false,
        };

        foreach (var (name, value) in extraSettings ?? new Dictionary<string, object>())
        {
            settings[name] = value;
        }

        var settingsPath = Path.Combine(dataFolder, "settings.json");
        File.WriteAllText(settingsPath, JsonSerializer.Serialize(settings));

        var desktopName = $"adbx-ui-test-{Guid.NewGuid():N}";
        var desktop = CreateDesktop(desktopName, IntPtr.Zero, IntPtr.Zero, 0, DesktopAllAccess, IntPtr.Zero);
        if (desktop == IntPtr.Zero)
            Assert.Inconclusive($"Couldn't create a hidden desktop ({Marshal.GetLastWin32Error()}).");

        Process process;
        try
        {
            process = StartOnDesktop(exe!, $"\"{settingsPath}\"", $@"WinSta0\{desktopName}");
        }
        catch
        {
            CloseDesktop(desktop);
            throw;
        }

        var pipe = new NamedPipeClientStream(".", $"adbx-debug-{process.Id}", PipeDirection.InOut);
        try
        {
            pipe.Connect(PipeTimeout);
        }
        catch
        {
            pipe.Dispose();
            process.Kill(entireProcessTree: true);
            CloseDesktop(desktop);
            throw;
        }

        return new(process, desktop, pipe, dataFolder) { _desktopName = desktopName };
    }

    /// <summary>The processor time the app used so far.</summary>
    public TimeSpan ProcessorTime
    {
        get
        {
            _process.Refresh();

            return _process.TotalProcessorTime;
        }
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

    public void Dispose()
    {
        _pipe.Dispose();

        if (!_process.HasExited)
            _process.Kill(entireProcessTree: true);

        _process.WaitForExit();
        _process.Dispose();
        CloseDesktop(_desktop);

        try
        {
            Directory.Delete(DataFolder, true);
        }
        catch (IOException)
        {
            // A thumbnail file still held by an exiting thread; the temp folder cleanup gets it later
        }
    }

    private static string? FindExe()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var bin = Path.Combine(dir.FullName, "ADB Explorer", "bin", "Debug");
            if (!Directory.Exists(bin))
                continue;

            foreach (var exe in Directory.EnumerateFiles(bin, "ADB Explorer.exe", SearchOption.AllDirectories))
                return exe;
        }

        return null;
    }

    private static Process StartOnDesktop(string exe, string arguments, string desktop)
    {
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = desktop };
        var commandLine = $"\"{exe}\" {arguments}";

        if (!CreateProcess(exe, commandLine, IntPtr.Zero, IntPtr.Zero, false, CreateNoWindow, IntPtr.Zero, Path.GetDirectoryName(exe), ref startup, out var info))
            throw new InvalidOperationException($"CreateProcess failed ({Marshal.GetLastWin32Error()})");

        CloseHandle(info.Thread);
        CloseHandle(info.Process);

        return Process.GetProcessById(info.ProcessId);
    }

    private const uint DesktopAllAccess = 0x01FF;
    private const uint CreateNoWindow = 0x08000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2;
        public IntPtr Reserved3, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attributes);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(string application, string commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, IntPtr environment, string? directory,
        ref StartupInfo startup, out ProcessInformation info);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
