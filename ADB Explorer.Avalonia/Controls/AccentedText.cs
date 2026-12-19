using ADB_Explorer.Helpers;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// Menu or tooltip text with its format's "{0}" in the accent color, the reverse of the drag ghost's label.
/// Reads back as its plain text, so code that matches headers and tips by text still finds it.
/// </summary>
public sealed class AccentedText : TextBlock
{
    private readonly string _text;

    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <param name="format">The format <paramref name="text"/> is made from; null or not matching leaves it plain.</param>
    public AccentedText(string text, string? format)
    {
        _text = text;

        if (InsertRange.Of(format, text) is not { } range)
        {
            Text = text;
            return;
        }

        var insert = new Run(text.Substring(range.Start, range.Length));
        insert[!TextElement.ForegroundProperty] = insert.GetResourceObservable("AccentFillColorDefaultBrush").ToBinding();

        Inlines = [new Run(text[..range.Start]), insert, new Run(text[(range.Start + range.Length)..])];
    }

    public override string ToString() => _text;
}
