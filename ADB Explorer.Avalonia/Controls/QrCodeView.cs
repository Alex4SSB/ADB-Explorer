using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>Draws a QR code's modules as square cells, snapped to whole pixels so phones read it reliably.</summary>
public class QrCodeView : Control
{
    public static readonly StyledProperty<bool[,]?> ModulesProperty =
        AvaloniaProperty.Register<QrCodeView, bool[,]?>(nameof(Modules));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<QrCodeView, double>(nameof(Size), 200);

    // As the Windows app's QR brushes: near-white and black, whatever the theme, for the phone's camera
    private static readonly IBrush Light = new SolidColorBrush(Color.FromRgb(0xFB, 0xFB, 0xFB));

    private static readonly IBrush Dark = Brushes.Black;

    static QrCodeView()
    {
        AffectsRender<QrCodeView>(ModulesProperty);
        AffectsMeasure<QrCodeView>(SizeProperty);
    }

    public bool[,]? Modules
    {
        get => GetValue(ModulesProperty);
        set => SetValue(ModulesProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Light, new Rect(Bounds.Size));

        if (Modules is not { } modules || modules.GetLength(0) == 0)
            return;

        var count = modules.GetLength(0);
        var cell = Math.Max(1, Math.Floor(Size / count));
        var offset = Math.Floor((Size - (cell * count)) / 2);

        for (int y = 0; y < count; y++)
        {
            for (int x = 0; x < count; x++)
            {
                if (modules[y, x])
                    context.FillRectangle(Dark, new Rect(offset + (x * cell), offset + (y * cell), cell, cell));
            }
        }
    }
}
