using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.IO.Compression;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Gets Google's Platform-Tools for an adb without mDNS: download, install, then use, as far as the user picks.</summary>
public sealed partial class PlatformToolsSetupViewModel : ObservableObject
{
    public enum StepState
    {
        Pending,
        Running,
        Done,
        Failed,
    }

    /// <summary>One numbered step; the checked steps run in order, and each needs the ones above it.</summary>
    public sealed partial class Step(int number, string title, Action<Step> checkedChanged) : ObservableObject
    {
        public int Number { get; } = number;

        public string Title { get; } = title;

        public string Label => $"{Number}. {Title}";

        [ObservableProperty]
        public partial StepState State { get; set; }

        [ObservableProperty]
        public partial double Progress { get; set; }

        [ObservableProperty]
        public partial string Detail { get; set; } = "";

        [ObservableProperty]
        public partial bool IsChecked { get; set; }

        partial void OnIsCheckedChanged(bool value) => checkedChanged(this);
    }

    public static Uri TermsPage { get; } = new("https://developer.android.com/studio/terms");

    private static string ZipName => OperatingSystem.IsMacOS() ? "platform-tools-latest-darwin.zip" : "platform-tools-latest-linux.zip";

    private static Uri ZipUrl => new($"https://dl.google.com/android/repository/{ZipName}");

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Android Studio's SDK folder on Linux, which <see cref="Services.AdbLocator"/> already looks in.</summary>
    public static string SdkFolder => Path.Combine(Home, "Android", "Sdk");

    private static string InstalledAdb => Path.Combine(SdkFolder, "platform-tools", "adb");

    private readonly HttpClient _client;
    private readonly Func<string, bool, Task<string?>> _pickPath;

    public PlatformToolsSetupViewModel(HttpClient client, Func<string, bool, Task<string?>> pickPath)
    {
        _client = client;
        _pickPath = pickPath;
        Steps =
        [
            new(1, Strings.Resources.S_PLATFORM_TOOLS_DOWNLOAD, Cascade),
            new(2, string.Format(Strings.Resources.S_PLATFORM_TOOLS_INSTALL, "~/Android/Sdk"), Cascade),
            new(3, Strings.Resources.S_PLATFORM_TOOLS_SET_DEFAULT, Cascade),
        ];

        foreach (var step in Steps)
        {
            step.IsChecked = true;
        }
    }

    public IReadOnlyList<Step> Steps { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool Agreed { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(ResetCommand))]
    [NotifyPropertyChangedFor(nameof(CanEditSteps))]
    public partial bool IsRunning { get; set; }

    /// <summary>Whether any step ran, so the steps can't be picked again until started over.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(ResetCommand))]
    [NotifyPropertyChangedFor(nameof(CanEditSteps))]
    public partial bool HasRun { get; set; }

    public bool CanEditSteps => !IsRunning && !HasRun;

    /// <summary>Checking a step checks the ones above it, which it needs; unchecking one unchecks the ones below.</summary>
    private void Cascade(Step changed)
    {
        foreach (var step in Steps)
        {
            if (changed.IsChecked && step.Number < changed.Number)
                step.IsChecked = true;
            else if (!changed.IsChecked && step.Number > changed.Number)
                step.IsChecked = false;
        }

        StartCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private static void OpenTerms() => MainViewModel.OpenUrl(TermsPage);

    /// <summary>Turns mDNS off in the settings, which hides its card.</summary>
    [RelayCommand]
    private static void DisableMdns() => CoreData.Settings.EnableMdns = false;

    private bool CanStart() => Agreed && !IsRunning && !HasRun && Steps.Any(s => s.IsChecked);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task Start()
    {
        var goal = Steps.Last(s => s.IsChecked).Number;

        // Only a download that stops there goes where the user picks; one to install goes to Downloads
        string folder;
        if (goal == 1)
        {
            if (await _pickPath(Strings.Resources.S_PLATFORM_TOOLS_SAVE_TO, false) is not { Length: > 0 } picked)
                return;

            folder = picked;
        }
        else
            folder = Path.Combine(Home, "Downloads");

        IsRunning = true;
        HasRun = true;
        try
        {
            var zip = await RunStep(Steps[0], step => DownloadAsync(folder, step));
            if (zip is null || goal == 1)
                return;

            if (await RunStep(Steps[1], step => InstallAsync(zip, step)) is null || goal == 2)
                return;

            await RunStep(Steps[2], _ => Task.FromResult<string?>(UseInstalledAdb()));
        }
        finally
        {
            IsRunning = false;
        }
    }

    private bool CanReset() => !IsRunning && HasRun;

    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset()
    {
        foreach (var step in Steps)
        {
            step.State = StepState.Pending;
            step.Progress = 0;
            step.Detail = "";
        }

        HasRun = false;
    }

    /// <summary>Runs one step off the UI thread; its result, or null when it failed.</summary>
    private static async Task<string?> RunStep(Step step, Func<Step, Task<string?>> work)
    {
        step.State = StepState.Running;
        try
        {
            var result = await Task.Run(() => work(step));
            step.State = StepState.Done;
            step.Progress = 100;

            return result;
        }
        catch (Exception e)
        {
            step.State = StepState.Failed;
            step.Detail = string.Format(Strings.Resources.S_PLATFORM_TOOLS_FAILED, e.Message);

            return null;
        }
    }

    private async Task<string?> DownloadAsync(string folder, Step step)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, ZipName);
        var partial = path + ".part";

        using (var response = await _client.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;

            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = File.Create(partial);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                if (total > 0)
                    Report(step, done * 100.0 / total);
            }
        }

        File.Move(partial, path, overwrite: true);
        Dispatcher.UIThread.Post(() => step.Detail = string.Format(Strings.Resources.S_PLATFORM_TOOLS_SAVED, path));

        return path;
    }

    /// <summary>Unpacks the ZIP's platform-tools folder into the SDK folder, over any older copy.</summary>
    private static Task<string?> InstallAsync(string zip, Step step)
    {
        var root = Path.GetFullPath(SdkFolder) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zip);
        var total = Math.Max(1, archive.Entries.Sum(e => e.Length));
        long done = 0;

        foreach (var entry in archive.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!target.StartsWith(root, StringComparison.Ordinal))
                throw new InvalidDataException(entry.FullName);

            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            // Unix modes come from the entry, so adb and fastboot stay executable.
            // Written beside the target and renamed over it: a running adb can't be written to, but can be replaced
            var temporary = target + ".new";
            entry.ExtractToFile(temporary, overwrite: true);
            File.Move(temporary, target, overwrite: true);
            done += entry.Length;
            Report(step, done * 100.0 / total);
        }

        if (!File.Exists(InstalledAdb))
            throw new FileNotFoundException(InstalledAdb);

        Dispatcher.UIThread.Post(() => step.Detail = InstalledAdb);

        return Task.FromResult<string?>(InstalledAdb);
    }

    /// <summary>Makes the installed adb the app's; the app then restarts adb and checks mDNS again.</summary>
    private static string UseInstalledAdb()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            CoreData.Settings.ManualAdbPath = InstalledAdb;
            CoreData.Settings.AdbSource = AppSettingsBase.AdbSourceMode.CustomPath;
        });

        return InstalledAdb;
    }

    private static void Report(Step step, double percent) => Dispatcher.UIThread.Post(() => step.Progress = percent);
}
