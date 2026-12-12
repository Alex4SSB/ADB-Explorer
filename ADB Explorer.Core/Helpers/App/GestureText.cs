namespace ADB_Explorer.Helpers;

/// <summary>How the app writes keyboard shortcuts in menus and tooltips, the same in every UI: Ctrl+Shift+C, Del, Enter.</summary>
public static class GestureText
{
    /// <param name="modifiers">Modifier names as the UI framework writes them (Control, Shift, Alt…), in order.</param>
    /// <param name="key">The key's name as the UI framework writes it (Delete, Return, D1, F2…).</param>
    public static string Format(IEnumerable<string> modifiers, string key)
    {
        var prefix = string.Concat(modifiers.Select(m => (m == "Control" ? "Ctrl" : m) + "+"));

        // Number keys are named D1, D2…
        if (key.Length > 1 && key[0] == 'D' && char.IsDigit(key[1]))
            key = key[1..];

        key = key switch
        {
            "Delete" => "Del",
            "Return" => "Enter",
            _ => key,
        };

        return prefix + key;
    }
}
