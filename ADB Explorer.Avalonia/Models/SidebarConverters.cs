using ADB_Explorer.ViewModels;
using Avalonia.Data.Converters;

namespace ADB_Explorer.AvaloniaUI.Models;

public static class SidebarConverters
{
    public static readonly FuncValueConverter<SidebarItemKind, bool> IsSeparator = new(kind => kind is SidebarItemKind.Separator);

    public static readonly FuncValueConverter<SidebarItemKind, bool> IsNotSeparator = new(kind => kind is not SidebarItemKind.Separator);
}
