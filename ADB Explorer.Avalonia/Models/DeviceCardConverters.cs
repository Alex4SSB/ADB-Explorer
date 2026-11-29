using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using Avalonia.Data.Converters;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>What a Devices page card shows for a device's state, as the Windows app's card triggers.</summary>
public static class DeviceCardConverters
{
    public static readonly FuncValueConverter<DeviceStatus, bool> IsOk = new(s => s is DeviceStatus.Ok);

    public static readonly FuncValueConverter<DeviceStatus, bool> IsUnauthorized = new(s => s is DeviceStatus.Unauthorized);

    public static readonly FuncValueConverter<DeviceStatus, bool> IsOffline = new(s => s is DeviceStatus.Offline);

    public static readonly FuncValueConverter<DeviceStatus, bool> IsLocked = new(s => s is DeviceStatus.Locked);

    public static readonly FuncValueConverter<DeviceStatus, bool> IsNotLocked = new(s => s is not DeviceStatus.Locked);

    /// <summary>The Admin icon: shown while root is possible or on, but not for a locked device.</summary>
    public static readonly FuncMultiValueConverter<object?, bool> RootShown = new(values =>
        values.ToList() is [RootStatus root, DeviceStatus status]
        && root is RootStatus.Disabled or RootStatus.Enabled
        && status is not DeviceStatus.Locked);

    /// <summary>Root is possible but off, so its icon is dimmed.</summary>
    public static readonly FuncValueConverter<RootStatus, double> RootOpacity = new(r => r is RootStatus.Disabled ? 0.45 : 1);

    public static readonly FuncValueConverter<RootStatus, string> RootTooltip = new(r => r is RootStatus.Enabled
        ? Strings.Resources.S_ROOT_ENABLED
        : Strings.Resources.S_ROOT_POSSIBLE);

    /// <summary>Unauthorized devices have no name yet; mDNS services without one say so.</summary>
    public static readonly FuncMultiValueConverter<object?, string> DisplayName = new(values =>
    {
        var list = values.ToList();
        var name = list.ElementAtOrDefault(0) as string ?? "";

        if (list.ElementAtOrDefault(1) is DeviceStatus.Unauthorized)
            return Strings.Resources.S_DEVICE_UNAUTH_NONAME;

        if (list.ElementAtOrDefault(2) is DeviceType.Service && name.Length == 0)
            return Strings.Resources.S_SERVICE_NONAME;

        return name;
    });

    /// <summary>The battery glyph for its level and charging state.</summary>
    public static readonly FuncMultiValueConverter<object?, VectorIcon> BatteryIcon = new(values =>
    {
        if (values.ToList() is not [byte level, Battery.ChargingState state] || state is Battery.ChargingState.Unknown)
            return BatteryIcons.Unknown;

        return BatteryIcons.Get(level, state is Battery.ChargingState.Charging);
    });

    /// <summary>Green when full, red when low, as the Windows app.</summary>
    public static readonly FuncMultiValueConverter<object?, Avalonia.Media.IBrush?> BatteryBrush = new(values =>
    {
        var list = values.ToList();
        if (list.ElementAtOrDefault(0) is true)
            return FullBrush;

        return list.ElementAtOrDefault(1) is true ? LowBrush : null;
    });

    public static readonly FuncMultiValueConverter<object?, bool> BatteryShown = new(values =>
        values.ToList() is [DeviceStatus.Ok, Battery.ChargingState state] && state is not Battery.ChargingState.Unknown
        && CoreData.Settings.PollBattery);

    public static readonly FuncValueConverter<string?, string> AndroidTooltip = new(v => $"Android {v}");

    public static readonly FuncMultiValueConverter<object?, bool> AndroidShown = new(values =>
        values.ToList() is [byte, DeviceStatus status] && status is not DeviceStatus.Locked);

    /// <summary>The action bar: shown while any of its items is - an unauthorized or offline device can still be removable.</summary>
    public static readonly FuncMultiValueConverter<object?, bool> ActionsShown = new(values =>
        values.ToList() is [DeviceStatus status, bool removable] && (status is DeviceStatus.Ok || removable));

    /// <summary>The single icon of a device that doesn't show one per connection (emulators, recovery, sideload).</summary>
    public static readonly FuncMultiValueConverter<object?, Avalonia.Controls.Control?> TypeIcon = new(values =>
    {
        var list = values.ToList();
        if (list.ElementAtOrDefault(0) is not DeviceType type)
            return null;

        const double size = 28;

        return type switch
        {
            DeviceType.Local => new Controls.VectorIconView { Icon = VectorIcons.UsbDevice, Size = size },
            DeviceType.Remote => new Controls.VectorIconView { Icon = VectorIcons.Wifi, Size = size },
            DeviceType.Emulator => new Controls.VectorIconView { Icon = VectorIcons.Bot, Size = size },
            DeviceType.Service => new Controls.ComposedIconView { Icon = ComposedIcons.WifiSearch, Size = size },
            _ when list.ElementAtOrDefault(1) is AppIcon icon => new Controls.AppIconView { Icon = icon, Size = size },
            _ => null,
        };
    });

    private static readonly Avalonia.Media.IBrush FullBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x10, 0x7C, 0x0F));

    private static readonly Avalonia.Media.IBrush LowBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xF4, 0x43, 0x36));
}
