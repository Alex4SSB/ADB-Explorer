using ADB_Explorer.Helpers;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// Text with the search query's matches boxed, as the Windows app's SearchHighlightStyle:
/// a solid border and a 25% fill in the highlight color, drawn behind the text.
/// </summary>
public sealed class HighlightTextBlock : TextBlock
{
    public static readonly StyledProperty<string?> QueryProperty =
        AvaloniaProperty.Register<HighlightTextBlock, string?>(nameof(Query));

    public static readonly StyledProperty<bool> CaseSensitiveProperty =
        AvaloniaProperty.Register<HighlightTextBlock, bool>(nameof(CaseSensitive));

    public static readonly StyledProperty<IBrush?> HighlightBrushProperty =
        AvaloniaProperty.Register<HighlightTextBlock, IBrush?>(nameof(HighlightBrush));

    static HighlightTextBlock()
    {
        AffectsRender<HighlightTextBlock>(QueryProperty, CaseSensitiveProperty, HighlightBrushProperty);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public string? Query
    {
        get => GetValue(QueryProperty);
        set => SetValue(QueryProperty, value);
    }

    public bool CaseSensitive
    {
        get => GetValue(CaseSensitiveProperty);
        set => SetValue(CaseSensitiveProperty, value);
    }

    public IBrush? HighlightBrush
    {
        get => GetValue(HighlightBrushProperty);
        set => SetValue(HighlightBrushProperty, value);
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (HighlightBrush is ISolidColorBrush brush && !string.IsNullOrEmpty(Query))
        {
            var ranges = SearchQuery.HighlightRanges(Text, Query, CaseSensitive);
            if (ranges.Count > 0)
            {
                var fill = new SolidColorBrush(brush.Color, 0.25);
                var pen = new Pen(brush, 1);

                using (context.PushClip(new Rect(Bounds.Size)))
                {
                    foreach (var (start, length) in ranges)
                    {
                        foreach (var rect in TextLayout.HitTestTextRange(start, length))
                            context.DrawRectangle(fill, pen, rect.Translate(origin).Deflate(0.5), 3, 3);
                    }
                }
            }
        }

        base.RenderTextLayout(context, origin);
    }
}
