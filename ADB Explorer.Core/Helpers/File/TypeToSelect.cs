namespace ADB_Explorer.Helpers;

/// <summary>Selecting a listed item by typing the start of its name.</summary>
public static class TypeToSelect
{
    /// <summary>
    /// The index of the next name starting with <paramref name="text"/>: after the single selected item, going
    /// around to the first match, or the first match with any other selection. -1 when nothing changes.
    /// </summary>
    public static int Find(IReadOnlyList<string> names, string? text, int selectedCount, int selectedIndex)
    {
        // Alt and Ctrl combinations arrive with empty or control character text, which would match every item
        if (string.IsNullOrEmpty(text) || char.IsControl(text[0]))
            return -1;

        var first = -1;
        for (var i = 0; i < names.Count; i++)
        {
            if (!names[i].StartsWith(text, StringComparison.OrdinalIgnoreCase))
                continue;

            if (selectedCount != 1 || selectedIndex < i)
                return i;

            if (first < 0)
                first = i;
        }

        return first;
    }
}
