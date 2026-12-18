using Avalonia.Data.Converters;

namespace ADB_Explorer.AvaloniaUI.Models;

public static class TabConverters
{
    /// <summary>A tab's close button shows only beside other tabs, as the Windows app's.</summary>
    public static readonly FuncValueConverter<int, bool> CanClose = new(count => count > 1);
}
