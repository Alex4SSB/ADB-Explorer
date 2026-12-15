namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>How this copy of the app was installed, fixed at build time.</summary>
public static class AppInstall
{
    /// <summary>
    /// Built for a package (.deb), whose package manager updates it; otherwise a portable archive.
    /// The release workflow publishes packages with <c>-p:AppPackaged=true</c>.
    /// </summary>
#if PACKAGED
    public const bool IsPackaged = true;
#else
    public const bool IsPackaged = false;
#endif
}
