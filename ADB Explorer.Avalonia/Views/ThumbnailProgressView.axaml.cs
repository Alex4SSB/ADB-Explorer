using ADB_Explorer.AvaloniaUI.Models;
using Avalonia.Controls;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The status bar's thumbnail loading sign, as the Windows app's ThumbProgressTooltip.</summary>
public partial class ThumbnailProgressView : UserControl
{
    private const double IconSize = 16;

    public ThumbnailProgressView()
    {
        InitializeComponent();

        // The Pictures icon of the file manager's sidebar: Mint's own, else the icon theme's
        IconHost.Content = DriveVisuals.CreateSymbolicImage(IconSize, "TextFillColorPrimaryBrush", "xsi-folder-pictures", "folder-pictures")
            ?? DriveVisuals.CreateThemeImage(IconSize, "folder-pictures", "folder");
    }
}
