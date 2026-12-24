#if DEBUG
namespace ADB_Explorer.Services;

/// <summary>
/// Debug builds only: a menu or toolbar entry as the debug pipe lists and runs it, so both apps' menus can be compared.
/// </summary>
/// <param name="Header">Null for a separator.</param>
public sealed record DebugMenu(string? Header, string? Gesture = null, bool IsEnabled = true, bool IsChecked = false, Action? Run = null, IReadOnlyList<DebugMenu>? Children = null)
{
    public static readonly DebugMenu Separator = new((string?)null);

    /// <summary>"Header [gesture] {children} | -- | !disabled | *checked", or "empty".</summary>
    public static string Describe(IReadOnlyCollection<DebugMenu> entries)
        => entries.Count == 0 ? "empty" : string.Join(" | ", entries.Select(e => e.Describe()));

    private string Describe()
    {
        if (Header is null)
            return "--";

        var text = Header;
        if (!IsEnabled)
            text = "!" + text;

        if (IsChecked)
            text = "*" + text;

        if (!string.IsNullOrEmpty(Gesture))
            text += $" [{Gesture}]";

        return Children is { Count: > 0 } ? $"{text} {{{Describe(Children)}}}" : text;
    }

    /// <summary>Lists <paramref name="entries"/>, or runs the one at <paramref name="path"/> ("New>Folder") through <paramref name="post"/>, as it may open a dialog.</summary>
    public static string ListOrRun(IReadOnlyCollection<DebugMenu> entries, string path, Action<Action> post)
    {
        if (path.Length == 0)
            return Describe(entries);

        DebugMenu? entry = null;
        foreach (var part in path.Split('>'))
        {
            entry = entries.FirstOrDefault(e => e.Header == part);
            if (entry is null)
                return $"error: no entry {part}";

            entries = entry.Children?.ToList() ?? [];
        }

        if (entry is not { IsEnabled: true, Run: { } run })
            return $"error: {path} can't run";

        post(run);

        return "ok";
    }

    /// <summary>The loaded tree node at a path, or of a device by its name.</summary>
    public static NavigationTreeNode? FindNode(IEnumerable<NavigationTreeNode> nodes, string target)
    {
        foreach (var node in nodes)
        {
            var name = node.Device is { } device ? device.Name : node.Path;
            if (name == target)
                return node;

            if (FindNode(node.Children, target) is { } nested)
                return nested;
        }

        return null;
    }
}
#endif
