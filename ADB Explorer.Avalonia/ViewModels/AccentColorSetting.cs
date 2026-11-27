using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The custom accent card: a swatch of the stored color (the desktop's accent until one is picked); no picker yet.</summary>
public sealed class AccentColorSetting(string description, object? icon)
    : ValueSetting(ExtractPropertyInfo(() => CoreData.Settings.AccentColorHex), description,
        ExtractPropertyInfo(() => CoreData.Settings.UseCustomAccent), icon)
{
    /// <summary>The stored color, or null while the desktop's accent is used.</summary>
    public IBrush? Swatch => Color.TryParse(CoreData.Settings.AccentColorHex, out var color) ? new SolidColorBrush(color) : null;

    public bool HasStoredColor => Swatch is not null;

    protected override string ValuePropertyName => nameof(Swatch);

    protected override void OnValueChanged()
    {
        base.OnValueChanged();
        OnPropertyChanged(nameof(HasStoredColor));
    }
}
