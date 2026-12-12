using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>Draws a QR code's modules as square cells, snapped to whole pixels so phones read it reliably.</summary>
public class QrCodeView : Control
{
    public static readonly StyledProperty<bool[,]?> ModulesProperty =
        AvaloniaProperty.Register<QrCodeView, bool[,]?>(nameof(Modules));

    /// <summary>The side in pixels; when unset, the width the view is given.</summary>
    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<QrCodeView, double>(nameof(Size), double.NaN);

    // As the Windows app's QR brushes: near-white and black, whatever the theme, for the phone's camera
    private static readonly IBrush Light = new SolidColorBrush(Color.FromRgb(0xFB, 0xFB, 0xFB));

    private static readonly IBrush Dark = Brushes.Black;

    static QrCodeView()
    {
        AffectsRender<QrCodeView>(ModulesProperty);
        AffectsMeasure<QrCodeView>(SizeProperty, ModulesProperty);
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

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = double.IsNaN(Size) ? availableSize.Width : Size;
        if (double.IsInfinity(side))
            side = 200;

        return new(side, side);
    }

    /// <summary>The modules and a quiet zone of one module fill the square, as in the Windows app's card.</summary>
    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        context.FillRectangle(Light, new Rect(0, 0, side, side));

        if (Modules is not { } modules || modules.GetLength(0) == 0)
            return;

        // The generator's own quiet zone is cropped, so exactly one light module rings the code
        var (first, count) = DarkSpan(modules);
        if (count == 0)
            return;

        var cell = side / (count + 2);

        // Each edge on a whole pixel, so cells differ by a pixel at most and none blur
        double Edge(int index) => Math.Round((index + 1) * cell);

        for (int y = 0; y < count; y++)
        {
            for (int x = 0; x < count; x++)
            {
                if (modules[first + y, first + x])
                    context.FillRectangle(Dark, new Rect(Edge(x), Edge(y), Edge(x + 1) - Edge(x), Edge(y + 1) - Edge(y)));
            }
        }
    }

    /// <summary>The first row (and column) holding a dark module, and how many rows the dark modules span.</summary>
    private static (int First, int Count) DarkSpan(bool[,] modules)
    {
        var size = modules.GetLength(0);
        var first = size;
        var last = -1;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (!modules[y, x])
                    continue;

                first = Math.Min(first, Math.Min(x, y));
                last = Math.Max(last, Math.Max(x, y));
            }
        }

        return last < 0 ? (0, 0) : (first, last - first + 1);
    }
}
