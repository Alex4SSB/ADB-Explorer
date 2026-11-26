using SkiaSharp;

namespace ADB_Explorer.Services;

/// <summary>
/// Android "bugdroid" head silhouette (no body/antennae shadow, just the head), used as the small
/// overlay badge composited onto the root drive icon (<see cref="Helpers.FileIconProvider.ComposeRootDriveIcon"/>),
/// mirroring how Windows paints its logo over the C: drive icon. Sourced from the official Android
/// brand assets as an SVG path (originally <c>Assets/Android_robot_head.svg</c>) and kept as code so
/// it renders sharp at any requested pixel size instead of being scaled from a stored raster/vector asset.
/// </summary>
internal static class AndroidRobotHeadIcon
{
    private const float ViewboxWidth = 918.6f;
    private const float ViewboxHeight = 515.1f;

    /// <summary>Width-to-height ratio of the source artwork; use it to size a badge without distorting it.</summary>
    public const float AspectRatio = ViewboxWidth / ViewboxHeight;

    private const string PathData = Models.Icons.BrandIcons.AndroidHeadPath;

    // The two eye circles from PathData, reconstructed with absolute coordinates so they can be painted in instead of left as holes.
    private const string EyePathData = Models.Icons.BrandIcons.AndroidEyesPath;

    private static readonly SKColor FillColor = new(0x3D, 0xDC, 0x84);
    private static readonly SKColor EyeColor = new(0x40, 0x40, 0x40);

    /// <summary>
    /// Renders the head at <paramref name="width"/> pixels wide; height is derived from <see cref="AspectRatio"/> so it can never be distorted.
    /// </summary>
    public static BitmapSource Render(int width)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);

        var height = Math.Max(1, (int)Math.Round(width / AspectRatio));

        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        using var path = SKPath.ParseSvgPathData(PathData);
        path.FillType = SKPathFillType.Winding;

        canvas.Scale(width / ViewboxWidth, height / ViewboxHeight);

        using var paint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
            Color = FillColor,
        };
        canvas.DrawPath(path, paint);

        using var eyePath = SKPath.ParseSvgPathData(EyePathData);
        paint.Color = EyeColor;
        canvas.DrawPath(eyePath, paint);

        return ApkVectorIconRenderer.ToBitmapSource(bitmap);
    }
}
