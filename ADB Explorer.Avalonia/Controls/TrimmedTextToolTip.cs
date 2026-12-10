using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>Any text cut short with an ellipsis shows in full as a tooltip on hover, as the Windows app's list columns do.</summary>
public static class TrimmedTextToolTip
{
    // Marks tips set here, so a tip set by a view is never replaced or cleared
    private static readonly AttachedProperty<bool> IsOwnTipProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("IsOwnTip", typeof(TrimmedTextToolTip));

    public static void Register() => InputElement.PointerEnteredEvent.AddClassHandler<TextBlock>(OnPointerEntered);

    private static void OnPointerEntered(TextBlock block, PointerEventArgs e)
    {
        if (block.TextTrimming == TextTrimming.None)
            return;

        var ownTip = block.GetValue(IsOwnTipProperty);
        if (ToolTip.GetTip(block) is not null && !ownTip)
            return;

        var trimmed = block.TextLayout.TextLines.Any(line => line.HasCollapsed);
        if (trimmed)
        {
            ToolTip.SetTip(block, block.Text ?? block.Inlines?.Text);
            block.SetValue(IsOwnTipProperty, true);
        }
        else if (ownTip)
        {
            block.ClearValue(ToolTip.TipProperty);
            block.SetValue(IsOwnTipProperty, false);
        }
    }
}
