namespace ADB_Explorer.Services;

/// <summary>What <see cref="ApkIconService"/> needs from the app it runs in; each app sets its own.</summary>
public class ApkIconPlatform
{
    /// <summary>The folder holding a subfolder of cached icons per device.</summary>
    public virtual string AppDataPath => ThumbnailStore.Platform.AppDataPath;

    /// <summary>The device whose apps are listed.</summary>
    public virtual LogicalDeviceViewModel? ActiveDevice => CoreData.GetActiveDevice();

    /// <summary>The listed apps of <see cref="ActiveDevice"/>; null before any listing.</summary>
    public virtual IReadOnlyList<PackageBase>? Packages => null;

    /// <summary>Whether the Apps drive is open, the only place icons are pulled from the device.</summary>
    public virtual bool IsAppDrive => false;

    /// <summary>Whether the app is in high contrast, where icons get no contrast plate.</summary>
    public virtual bool IsHighContrast => false;

    /// <summary>The window background in high contrast, which icons are checked against.</summary>
    public virtual SkiaSharp.SKColor? HighContrastBackground => null;

    /// <summary>Whether the app's theme is dark, which decides the contrast plate's ink.</summary>
    public virtual bool IsDarkTheme => true;

    /// <summary>Raised when the app's theme changes, so shown icons get their plates again.</summary>
    public event Action? ThemeChanged;

    protected void RaiseThemeChanged() => ThemeChanged?.Invoke();

    /// <summary>Runs <paramref name="action"/> on the UI thread, after what it's doing now.</summary>
    public virtual void Post(Action action) => PlatformServices.Dispatcher.Post(action);
}
