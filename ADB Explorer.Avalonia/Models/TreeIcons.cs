using ADB_Explorer.ViewModels;
using Avalonia.Data.Converters;
using FluentAvalonia.UI.Controls;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>Stand-in symbols for navigation tree nodes, until the tree draws the app's icons.</summary>
public static class TreeIcons
{
    public static readonly FuncValueConverter<NavigationTreeNode?, FASymbol> Converter = new(For);

    public static readonly FuncValueConverter<bool, string> ChevronConverter = new(expanded => expanded ? "\u2304" : "\u203A");

    public static FASymbol For(NavigationTreeNode? node)
    {
        if (node is null)
            return FASymbol.Folder;

        if (node.Device is not null)
            return FASymbol.CellPhone;

        if (node.IsSavedLocation)
            return FASymbol.Star;

        if (node.Drive is { } drive)
            return DriveIcons.For(drive.Type);

        return FASymbol.Folder;
    }
}
