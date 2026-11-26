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
}
