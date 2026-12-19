namespace ADB_Explorer.Helpers;

/// <summary>Where a format's "{0}" landed in a text made from it, so the UI can accent it.</summary>
public static class InsertRange
{
    private const string Placeholder = "{0}";

    /// <returns>The inserted part's start and length, or null when <paramref name="text"/> isn't made from <paramref name="format"/>.</returns>
    public static (int Start, int Length)? Of(string? format, string? text)
    {
        if (string.IsNullOrEmpty(format) || string.IsNullOrEmpty(text))
            return null;

        var index = format.IndexOf(Placeholder, StringComparison.Ordinal);
        if (index < 0)
            return null;

        var prefix = format[..index];
        var suffix = format[(index + Placeholder.Length)..];
        var length = text.Length - prefix.Length - suffix.Length;
        if (length <= 0
            || !text.StartsWith(prefix, StringComparison.Ordinal)
            || !text.EndsWith(suffix, StringComparison.Ordinal))
            return null;

        return (index, length);
    }
}
