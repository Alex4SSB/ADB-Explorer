using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The window's <c>motion</c> class, which the styled transitions need, follows the animations setting.</summary>
public partial class MainWindow
{
    private void InitializeMotion()
    {
        ApplyMotion();
        CoreData.Settings.PropertyChanged += OnMotionSettingChanged;
    }

    private void OnMotionSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettingsBase.DisableAnimation))
            ApplyMotion();
    }

    private void ApplyMotion() => Classes.Set(Motion.WindowClass, Motion.Enabled);
}
