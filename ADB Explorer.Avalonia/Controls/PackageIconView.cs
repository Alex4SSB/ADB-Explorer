using System.ComponentModel;
using System.Runtime.CompilerServices;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// An app's launcher icon, loaded from its APK when shown, as the Windows app's PackageIconViewModel:
/// a gray robot while it loads, a green one when the APK has no icon.
/// </summary>
public class PackageIconView : Image
{
    private static readonly ConditionalWeakTable<SKBitmap, Bitmap> Converted = new();

    private readonly PackageBase _package;

    public PackageIconView(PackageBase package, double size)
    {
        _package = package;
        Width = size;
        Height = size;
        Stretch = Stretch.Uniform;
    }

    /// <summary>An Avalonia bitmap of <paramref name="bitmap"/>; each one is converted once.</summary>
    public static Bitmap ToBitmap(SKBitmap bitmap) => Converted.GetValue(bitmap, b =>
    {
        using var data = b.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = data.AsStream();
        return new Bitmap(stream);
    });

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _package.PropertyChanged += OnPackageChanged;
        _package.DisplayedIconInvalidated += OnIconInvalidated;

        if (_package.IconBitmap is null)
        {
            if (!ApkIconService.IsLoadingStopped && !_package.IconLoadCompleted)
                ApkIconService.BeginLoadForPackage(_package, ApkIconService.ApkLoadPriority.Visible);
        }
        else
        {
            ApkIconService.BeginEnsureLabelForPackage(_package, ApkIconService.ApkLoadPriority.Visible);
        }

        Show();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _package.PropertyChanged -= OnPackageChanged;
        _package.DisplayedIconInvalidated -= OnIconInvalidated;
    }

    // A clock face learned to need hands: drawn at the current time, as the Windows app redraws on its next bind
    private void OnIconInvalidated(object? sender, EventArgs e) => Show();

    private void OnPackageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PackageBase.IconBitmap) or nameof(PackageBase.IconLoadCompleted))
            Show();
    }

    private void Show()
    {
        SKBitmap face;
        if (_package.IconBitmap is { } icon)
            face = ApkIconService.ForIconView(icon, _package.Name, _package.DeviceSerial) ?? icon;
        else if (_package.IconLoadCompleted)
            face = DefaultAndroidPackageIcon.Bitmap;
        else
            face = DefaultAndroidPackageIcon.GrayscaleBitmap;

        Source = ToBitmap(face);
    }
}
