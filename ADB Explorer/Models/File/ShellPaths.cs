using Vanara.Windows.Shell;

namespace ADB_Explorer.Models;

/// <summary>Windows shell items as Core <see cref="FilePath"/>s.</summary>
public static class ShellPaths
{
    extension(FilePath path)
    {
        /// <summary>The shell item a Windows path was made from; absent for Android paths.</summary>
        public ShellItem? ShellItem
        {
            get => path.PlatformItem as ShellItem;
            set => path.PlatformItem = value;
        }
    }

    /// <summary>The path, name and kind the shell reports for <paramref name="item"/>.</summary>
    public static (string FullPath, string FullName, bool IsFolder) Describe(ShellItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        string fullPath = "";
        string? fullName = null;
        try
        {
            fullPath = item.ParsingName ?? "";
            fullName = item.GetDisplayName(ShellItemDisplayString.ParentRelativeParsing);

            return (fullPath, fullName ?? FileHelper.GetFullName(fullPath), item.IsNonArchiveFolder());
        }
        catch
        {
            if (string.IsNullOrEmpty(fullPath))
                fullPath = item.ParsingName ?? "";

            return (fullPath, fullName ?? FileHelper.GetFullName(fullPath), false);
        }
    }

    public static FilePath ToFilePath(ShellItem item) => new ShellFilePath(item);

    private sealed class ShellFilePath(ShellItem item) : FilePath(Describe(item), item);
}
