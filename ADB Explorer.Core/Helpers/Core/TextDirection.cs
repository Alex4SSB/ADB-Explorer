namespace ADB_Explorer.Helpers;

/// <summary>Right-to-left detection for names and labels.</summary>
public static class TextDirection
{
    // http://www.unicode.org/Public/6.0.0/ucd/UnicodeData.txt
    private static readonly (char First, char Last)[] RtlRanges =
    [
        ('֐', 'ޱ'), // Hebrew, Arabic, Syriac, & Thaana
        ('יִ', '﷽'), // Hebrew & Arabic ligatures
        ('ﹰ', 'ﻼ'), // More Arabic
    ];

    /// <summary>Whether <paramref name="c"/> is a right-to-left character, except for the RTL mark 200F.</summary>
    public static bool IsRtlCharacter(char c)
    {
        foreach (var (first, last) in RtlRanges)
        {
            if (c >= first && c <= last)
                return true;
        }

        return false;
    }

    /// <summary>Whether <paramref name="text"/> contains at least one right-to-left character, except for the RTL mark 200F.</summary>
    public static bool ContainsRtl(string text)
    {
        foreach (char c in text)
        {
            if (IsRtlCharacter(c))
                return true;
        }

        return false;
    }

    public const char LTR_MARK = '\u200E';
    public const char RTL_MARK = '\u200F';

    /// <summary>Wraps text with no RTL characters in LTR marks, so its edge punctuation
    /// (e.g. a closing parenthesis) stays with it inside right-to-left text.</summary>
    public static string GuardLtrInRtl(string text)
    {
        if (string.IsNullOrEmpty(text) || ContainsRtl(text))
            return text;

        return $"{LTR_MARK}{text}{LTR_MARK}";
    }
}
