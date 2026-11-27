using ADB_Explorer.ViewModels;
using System.Globalization;
using Avalonia.Data.Converters;

namespace ADB_Explorer.AvaloniaUI.Models;

public static class SettingsConverters
{
    public static readonly FuncValueConverter<SettingCardAppearance?, bool> IsCaution = new(value => value is SettingCardAppearance.Caution);

    public static readonly FuncValueConverter<SettingCardAppearance?, bool> IsDanger = new(value => value is SettingCardAppearance.Danger);

    /// <summary>A link card, whose button covers the whole card.</summary>
    public static readonly FuncValueConverter<object?, bool> IsLink = new(value => value is LinkSetting);

    public static readonly FuncValueConverter<CultureInfo?, bool> IsInvariant = new(culture => Equals(culture, CultureInfo.InvariantCulture));

    public static readonly FuncValueConverter<CultureInfo?, bool> IsNotInvariant = new(culture => !Equals(culture, CultureInfo.InvariantCulture));

    public static readonly IValueConverter IntToDecimal = new FuncValueConverter<int, decimal?>(
        value => value,
        value => (int)(value ?? 0));
}
