namespace ADB_Explorer.Models.Icons;

/// <summary>Composed icons that differ by OS, derived from the generated <see cref="ComposedIcons"/>.</summary>
public static class PlatformIcons
{
    /// <summary>The start of the accent layer's two strokes in <see cref="ComposedIcons.ItemPath"/>; the dots come before it.</summary>
    private const string ItemPathStrokesStart = "M6.86523438 5C";

    /// <summary>The strokes span x 2.5 to 10 of the artboard; mirroring around their middle keeps them in place.</summary>
    private const double ItemPathStrokesMirror = 12.5;

    /// <summary>The item path icon with the separators the OS writes: "\\.." on Windows, "//.." elsewhere.</summary>
    public static ComposedIcon ItemPath { get; } = OperatingSystem.IsWindows() ? ComposedIcons.ItemPath : ForwardSlashItemPath();

    /// <summary><see cref="ItemPath"/> in the text color only, as setting cards draw it.</summary>
    public static ComposedIcon ItemPathMono { get; } = ItemPath with
    {
        Name = $"{ItemPath.Name}Mono",
        Layers = [.. ItemPath.Layers.Select(l => l with { Role = ComposedLayerRole.Mono })],
    };

    private static ComposedIcon ForwardSlashItemPath()
    {
        var icon = ComposedIcons.ItemPath;
        var accent = icon.Layers.FirstOrDefault(l => l.Role is ComposedLayerRole.Accent);
        var split = accent?.Data.IndexOf(ItemPathStrokesStart, StringComparison.Ordinal) ?? -1;

        // Regenerated data that no longer matches is drawn as it is rather than broken
        if (accent is null || split <= 0)
            return icon;

        var dots = accent.Data[..split].TrimEnd().TrimEnd('Z', ' ') + "Z";
        var strokes = accent.Data[split..];
        double[] mirror = [-1, 0, 0, 1, ItemPathStrokesMirror, 0];

        List<ComposedIconLayer> layers = [.. icon.Layers.Where(l => l != accent)];
        layers.Add(accent with { Data = dots });
        layers.Add(accent with { Data = strokes, Transform = mirror });

        return icon with { Name = $"{icon.Name}Unix", Layers = layers };
    }
}
