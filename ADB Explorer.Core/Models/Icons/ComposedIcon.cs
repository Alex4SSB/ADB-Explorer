namespace ADB_Explorer.Models.Icons;

/// <summary>Which brush a <see cref="ComposedIconLayer"/> is filled with.</summary>
public enum ComposedLayerRole
{
    /// <summary>The icon's foreground.</summary>
    Mono,

    /// <summary>The accent color, like badges.</summary>
    Accent,

    /// <summary>The critical (error) color.</summary>
    Critical,

    /// <summary>The caution (warning) color.</summary>
    Caution,
}

/// <summary>A rectangle in artboard units.</summary>
public readonly record struct IconRect(double X, double Y, double Width, double Height);

/// <param name="Transform">An affine matrix (m11, m12, m21, m22, offsetX, offsetY) applied to the shape.</param>
/// <param name="Clip">Path data: only the part of the shape inside it is drawn.</param>
/// <param name="Exclude">Path data cut out of <paramref name="Clip"/> (or of the whole shape).</param>
/// <param name="Color">A fixed ARGB fill used instead of the role's brush, unless the icon is drawn monochrome.</param>
public sealed record ComposedIconLayer(ComposedLayerRole Role, string Data, double[]? Transform = null, string? Clip = null, string? Exclude = null, uint? Color = null);

/// <param name="Artboard">The source SVG's size (16, 20 or 24).</param>
/// <param name="Viewport">The part of the artboard that fills the icon's square, as the Windows app crops it.</param>
/// <param name="LetterBox">Where the translated <c>S_RENAME_ICON_LETTER</c> is fitted, in the accent color (the rename icon's "A").</param>
public sealed record ComposedIcon(string Name, double Artboard, IconRect Viewport, IReadOnlyList<ComposedIconLayer> Layers, IconRect? LetterBox = null);
