using System.Diagnostics;
using System.Runtime.InteropServices;
using ADB_Explorer.Platform.Linux;
using Avalonia.Platform;
using SkiaSharp;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// A Linux executable can't hold an icon, so file managers (Nemo, Caja, Nautilus) show the app's own icon from the
/// file's <c>metadata::custom-icon</c>, which this sets once to a PNG of the app icon in the user's data folder.
/// </summary>
public static class ExecutableIcon
{
    private const string Attribute = "metadata::custom-icon";

    public static void Apply()
    {
        // Run by "dotnet adb-explorer.dll", the process is dotnet's own
        if (!OperatingSystem.IsLinux() || Environment.ProcessPath is not { } exe || Path.GetFileName(exe) != "adb-explorer")
            return;

        _ = Task.Run(() =>
        {
            try
            {
                var png = WritePng();
                var uri = new Uri(png).AbsoluteUri;
                if (Gio("info", "-a", Attribute, exe).Contains(uri, StringComparison.Ordinal))
                    return;

                Gio("set", exe, Attribute, uri);
            }
            catch (Exception e)
            {
                // No gio, or a read-only file system: the file keeps its generic icon
                Console.Error.WriteLine($"Setting the executable's icon failed: {e.Message}");
            }
        });
    }

    /// <summary>The icon's largest image as a PNG, rewritten only when missing.</summary>
    private static string WritePng()
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(dataHome))
            dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");

        var folder = Path.Combine(dataHome, "adb-explorer");
        var path = Path.Combine(folder, "app_icon.png");
        if (File.Exists(path))
            return path;

        Directory.CreateDirectory(folder);
        using var stream = AssetLoader.Open(new Uri("avares://adb-explorer/Assets/app_icon.ico"));
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);

        var (frames, pngs) = IcoFrames.Read(bytes.ToArray());
        if (pngs.Count > 0)
        {
            File.WriteAllBytes(path, pngs.MaxBy(p => p.Length)!);
            return path;
        }

        var largest = frames.MaxBy(f => f.Width)!;
        using var bitmap = new SKBitmap(largest.Width, largest.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        Marshal.Copy((int[])(object)largest.Pixels, 0, bitmap.GetPixels(), largest.Pixels.Length);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());

        return path;
    }

    private static string Gio(params string[] args)
    {
        var start = new ProcessStartInfo("gio") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return output;
    }
}
