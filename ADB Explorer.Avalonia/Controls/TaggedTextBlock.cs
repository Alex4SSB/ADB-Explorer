using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// Shows a translated text that may hold XAML tags (Span, Italic, Bold, LineBreak), as the Windows app's
/// TextHelper.AltText; a text without tags as it is.
/// </summary>
public sealed class TaggedTextBlock : TextBlock
{
    public static readonly StyledProperty<string?> TaggedTextProperty =
        AvaloniaProperty.Register<TaggedTextBlock, string?>(nameof(TaggedText));

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public string? TaggedText
    {
        get => GetValue(TaggedTextProperty);
        set => SetValue(TaggedTextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TaggedTextProperty)
            Build(TaggedText ?? "");
    }

    private void Build(string text)
    {
        Inlines?.Clear();
        if (!text.StartsWith('<'))
        {
            Text = text;
            return;
        }

        try
        {
            Inlines = [Element(XElement.Parse(text, LoadOptions.PreserveWhitespace))];
        }
        catch (XmlException)
        {
            // A translation with broken tags still shows
            Text = text;
        }
    }

    private static Inline Element(XElement element)
    {
        if (element.Name.LocalName is "LineBreak")
            return new LineBreak();

        var span = new Span();
        if (element.Name.LocalName is "Italic")
            span.FontStyle = FontStyle.Italic;
        else if (element.Name.LocalName is "Bold")
            span.FontWeight = FontWeight.Bold;

        if (double.TryParse(element.Attribute("FontSize")?.Value, CultureInfo.InvariantCulture, out var size))
            span.FontSize = size;

        foreach (var node in element.Nodes())
        {
            if (node is XElement child)
                span.Inlines.Add(Element(child));
            else if (node is XText run)
                span.Inlines.Add(new Run(run.Value));
        }

        return span;
    }
}
