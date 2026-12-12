namespace ADB_Explorer.Models;

/// <summary>Which edge of a tab's page area a new split pane is placed against.</summary>
public enum SplitSide
{
    Left,
    Right,
    Top,
    Bottom,
}

public static class SplitSideExtensions
{
    /// <summary>The pane goes above or below the tab's own, rather than beside it.</summary>
    public static bool IsStacked(this SplitSide side) => side is SplitSide.Top or SplitSide.Bottom;

    /// <summary>The pane takes the tab's own place in the list, the left or top one.</summary>
    public static bool IsFirst(this SplitSide side) => side is SplitSide.Left or SplitSide.Top;
}
