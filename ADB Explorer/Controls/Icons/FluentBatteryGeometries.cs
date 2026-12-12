namespace ADB_Explorer.Controls;

/// <summary>Geometries for <see cref="BatteryIcons"/>, parsed once each.</summary>
internal static class FluentBatteryGeometries
{
    public static readonly Geometry Unknown = Geometry.Parse(BatteryIcons.Unknown.Data);

    private static readonly Dictionary<VectorIcon, Geometry> Parsed = [];

    public static Geometry Get(int levelPercent, bool charging)
    {
        var icon = BatteryIcons.Get(levelPercent, charging);

        lock (Parsed)
        {
            if (!Parsed.TryGetValue(icon, out var geometry))
                Parsed[icon] = geometry = Geometry.Parse(icon.Data);

            return geometry;
        }
    }
}
