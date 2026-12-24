using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Platform.Linux;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using DriveType = ADB_Explorer.Models.AbstractDrive.DriveType;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>Drive card icons and texts, matching the Windows app's drive view.</summary>
public static class DriveVisuals
{
    /// <summary>The card icon's size, as in the Windows app.</summary>
    public const double IconSize = 48;

    /// <summary>The Android head on the root drive, as a share of the icon's width (the Windows app's ratio).</summary>
    private const double RootBadgeRatio = 0.55;

    private const double SmallRootBadgeWidth = 12;

    private static readonly Dictionary<string, Bitmap> Bitmaps = [];

    /// <summary>(Type, IsTrashEmpty) to the card's icon: the icon theme's, with the root drive's badge.</summary>
    public static readonly FuncMultiValueConverter<object?, Control?> Icon = new(values =>
    {
        var list = values.ToList();
        if (list is not [DriveType type, bool trashEmpty])
            return null;

        return CreateIcon(type, trashEmpty, IconSize);
    });

    /// <summary>(Available, Size) to "x free of y".</summary>
    public static readonly FuncMultiValueConverter<object?, string> FreeSpace = new(values =>
    {
        var list = values.ToList();

        return list is [string available, string size] ? string.Format(Strings.Resources.S_DRIVE_FREE_SPACE, available, size) : "";
    });

    /// <summary>Hides the usage bar of a drive whose usage is unknown (-1), keeping its room.</summary>
    public static readonly FuncValueConverter<sbyte, double> UsageOpacity = new(usage => usage == -1 ? 0 : 1);

    /// <summary>(UsageP, bar width) to the fill's width, so its rounded ends keep their shape.</summary>
    public static readonly FuncMultiValueConverter<object?, double> UsageWidth = new(values =>
    {
        var list = values.ToList();
        if (list is not [sbyte usage, double width])
            return 0;

        return width * Math.Clamp((int)usage, 0, 100) / 100;
    });

    public static readonly IValueConverter IsType = new FuncValueConverter<DriveType, string, bool>((type, name) => type.ToString() == name);

    /// <summary>The drives section's down chevron, turned up while expanded, as the Windows app's expander.</summary>
    public static readonly FuncValueConverter<bool?, ITransform> SectionChevronTurn = new(expanded => TransformOperations.Parse(expanded is true ? "rotate(180deg)" : "rotate(0deg)"));

    public static readonly FuncValueConverter<long?, bool> IsUnknownCount = new(count => count == -1);

    public static readonly FuncValueConverter<sbyte, string> UsageTooltip = new(usage => string.Format(Strings.Resources.S_DRIVE_USAGE_TOOLTIP, usage));

    /// <summary>(ItemsCount, ItemsCountText, Type) to a virtual drive's second line.</summary>
    public static readonly FuncMultiValueConverter<object?, string> VirtualSubtitle = new(values =>
    {
        var list = values.ToList();
        if (list is not [var count, string countText, DriveType type])
            return "";

        // As the Windows card: 0 and -1 (unknown) show "empty" ("??" for apps), except an empty Temp
        var emptyOrUnknown = count is 0L or -1L;
        if (!emptyOrUnknown || (type is DriveType.Temp && count is 0L))
            return countText;

        return type is DriveType.Package ? "??" : Strings.Resources.S_DRIVE_EMPTY_TRASH;
    });

    public static Control? CreateIcon(DriveType type, bool trashEmpty, double size)
    {
        if (type is DriveType.Unknown)
            return null;

        var panel = new Panel { Width = size, Height = size };
        if (CreateIconImage(size, IconNames(type, trashEmpty)) is { } image)
            panel.Children.Add(image);

        if (type is DriveType.Root)
        {
            // The Windows app's badge width (12 px on small icons, else 55%) and top offset; centered across the disk
            var badgeWidth = size < 32 ? SmallRootBadgeWidth : size * RootBadgeRatio;
            var badge = BrandIconFactory.Create(BrandIcons.AndroidHead, badgeWidth / BrandIcons.AndroidHead.Width * BrandIcons.AndroidHead.Height);
            badge.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
            badge.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            badge.Margin = new Thickness(0, size / 6, 0, 0);
            panel.Children.Add(badge);
        }

        // Icon themes have one artwork for light and dark, and some disks are nearly white: the light theme outlines them
        if (!LinuxHighContrast.IsActive)
            panel.Bind(Visual.EffectProperty, panel.GetResourceObservable("DriveIconOutline"));

        return panel;
    }

    /// <summary>
    /// A drive's theme icon; in high contrast its symbolic variant in the text color, as GTK's own high contrast
    /// icons, since full color drive artwork is pale grey in some themes (Mint-Y).
    /// </summary>
    private static Control? CreateIconImage(double size, string[] names)
    {
        if (!LinuxHighContrast.IsActive)
            return CreateThemeImage(size, names);

        return CreateSymbolicImage(size, "SystemColorWindowTextColorBrush", names) ?? CreateThemeImage(size, names);
    }

    /// <summary>The first of <paramref name="names"/> with a symbolic (one color) variant in the icon theme, painted with a brush resource.</summary>
    public static Control? CreateSymbolicImage(double size, string brushKey, params string[] names)
    {
        var pixels = (int)Math.Ceiling(size * 2);
        var path = ThemeIcon.FindFile(LinuxLook.Appearance.IconTheme, pixels, [.. names.Select(n => n + "-symbolic")]);
        if (path is null || LoadBitmap(path, pixels) is not { } bitmap)
            return null;

        var tinted = new Border
        {
            Width = size,
            Height = size,
            OpacityMask = new ImageBrush(bitmap) { Stretch = Stretch.Uniform },
        };
        tinted.Bind(Border.BackgroundProperty, tinted.GetResourceObservable(brushKey));

        return tinted;
    }

    /// <summary>The first of <paramref name="names"/> in the icon theme, read at twice the size for sharp scaling.</summary>
    public static Image? CreateThemeImage(double size, params string[] names) => CreateThemeImage(size, 0, names);

    /// <param name="minPixels">The smallest artwork to read, for themes whose smallest icons drop details.</param>
    public static Image? CreateThemeImage(double size, int minPixels, params string[] names)
    {
        var pixels = Math.Max((int)Math.Ceiling(size * 2), minPixels);
        var path = ThemeIcon.FindFile(LinuxLook.Appearance.IconTheme, pixels, names);
        if (path is null || LoadBitmap(path, pixels) is not { } bitmap)
            return null;

        // Sized by height only, so icons that aren't square keep their proportions
        return new Image { Source = bitmap, Height = size, Stretch = Avalonia.Media.Stretch.Uniform };
    }

    /// <summary>A picture file (PNG, SVG, ...) as an image <paramref name="size"/> high, or null when it can't be read.</summary>
    public static Image? CreateFileImage(double size, string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            if (LoadBitmap(path, (int)Math.Ceiling(size * 2)) is not { } bitmap)
                return null;

            return new Image { Source = bitmap, Height = size, Stretch = Avalonia.Media.Stretch.Uniform };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Theme icon names per drive type, most specific first; mirrors the Windows app's DLL icons.</summary>
    private static string[] IconNames(DriveType type, bool trashEmpty) => type switch
    {
        DriveType.Trash when trashEmpty => ["user-trash"],
        DriveType.Trash => ["user-trash-full", "user-trash"],
        DriveType.External => ["drive-removable-media-usb", "drive-removable-media", "drive-harddisk"],
        DriveType.Expansion or DriveType.Emulated => ["media-flash-sd-mmc", "media-flash", "drive-removable-media"],
        DriveType.Package => ["application-vnd.android.package-archive", "system-software-install", "application-x-executable"],
        _ => ["drive-harddisk"],
    };

    /// <summary>A theme icon file as a bitmap; SVGs are drawn at <paramref name="pixels"/> high.</summary>
    private static Bitmap? LoadBitmap(string path, int pixels)
    {
        var isSvg = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
        var key = isSvg ? $"{path}|{pixels}" : path;

        lock (Bitmaps)
        {
            if (!Bitmaps.TryGetValue(key, out var bitmap))
            {
                bitmap = isSvg ? SvgRaster.Render(path, pixels) : new Bitmap(path);
                if (bitmap is null)
                    return null;

                Bitmaps[key] = bitmap;
            }

            return bitmap;
        }
    }
}
