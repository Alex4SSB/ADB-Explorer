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

    /// <summary>A card that opens, whose header covers the whole card.</summary>
    public static readonly FuncValueConverter<object?, bool> IsExpander = new(value => value is LongDescriptionSetting or MultiLinkSetting);

    public static readonly FuncValueConverter<CultureInfo?, bool> IsInvariant = new(culture => Equals(culture, CultureInfo.InvariantCulture));

    public static readonly FuncValueConverter<CultureInfo?, bool> IsNotInvariant = new(culture => !Equals(culture, CultureInfo.InvariantCulture));

    /// <summary>" - v36.0.2" after the ADB group's name once the version is known, as the Windows app's group list.</summary>
    public static readonly FuncMultiValueConverter<object?, string> AdbGroupSuffix = new(values =>
    {
        var list = values.ToList();
        if (list.Count < 2 || list[0] is not "ADB" || list[1] is not Version version)
            return "";

        return $" - v{version}";
    });

    public static readonly IValueConverter IntToDecimal = new FuncValueConverter<int, decimal?>(
        value => value,
        value => (int)(value ?? 0));
}
