using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Models;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Sorting per location: each folder's sort is kept in the shared settings, as in the Windows app.</summary>
public sealed partial class ExplorerPaneViewModel
{
    /// <summary>What the Sort menus offer, in the Windows app's order: the Apps drive has its own columns.</summary>
    public IReadOnlyList<(string Name, SortColumn Column)> SortChoices => IsAppDrive
        ?
        [
            (Strings.Resources.S_COLUMN_NAME, SortColumn.Name),
            (DateColumnHeader, SortColumn.Modified),
            (TypeColumnHeader, SortColumn.Type),
            (SizeColumnHeader, SortColumn.Size),
        ]
        :
        [
            (Strings.Resources.S_COLUMN_NAME, SortColumn.Name),
            (DateColumnHeader, SortColumn.Modified),
            (SizeColumnHeader, SortColumn.Size),
            (TypeColumnHeader, SortColumn.Type),
        ];

    /// <summary>Keeps the current sort for the folder shown, when sorting per location is on.</summary>
    private void RememberSort()
    {
        if (!CoreData.Settings.SortingPerLocation || IsSearchMode || IsDrivesView)
            return;

        var direction = SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        CoreData.Settings.LocationSorting[CurrentPath] = new(ToSortingProperty(SortColumn), direction);
    }

    /// <summary>Applies the sort kept for <see cref="CurrentPath"/>, or name ascending when none is.</summary>
    private void RestoreSort()
    {
        if (!CoreData.Settings.SortingPerLocation || IsDrivesView)
            return;

        if (CoreData.Settings.LocationSorting.TryGetValue(CurrentPath, out var sort))
        {
            // A sort this kind of folder has no column for sorts by name, as in the Windows app
            SortColumn = ToSortColumn(sort.Property) ?? SortColumn.Name;
            SortDescending = sort.Direction is ListSortDirection.Descending;
        }
        else
        {
            SortColumn = SortColumn.Name;
            SortDescending = false;
        }
    }

    /// <summary>The Apps drive shows package type, UID and version in the date, type and size columns.</summary>
    private SortingProperty ToSortingProperty(SortColumn column)
    {
        if (IsAppDrive)
        {
            return column switch
            {
                SortColumn.Modified => SortingProperty.Type,
                SortColumn.Type => SortingProperty.UserId,
                SortColumn.Size => SortingProperty.Version,
                _ => SortingProperty.Name,
            };
        }

        return column switch
        {
            SortColumn.Modified => SortingProperty.Date,
            SortColumn.Type => SortingProperty.Type,
            SortColumn.Size => SortingProperty.Size,
            _ => SortingProperty.Name,
        };
    }

    /// <returns>The column, or null for a sort this kind of folder has no column for.</returns>
    private SortColumn? ToSortColumn(SortingProperty property)
    {
        if (IsAppDrive)
        {
            return property switch
            {
                SortingProperty.Name => SortColumn.Name,
                SortingProperty.Type => SortColumn.Modified,
                SortingProperty.UserId => SortColumn.Type,
                SortingProperty.Version => SortColumn.Size,
                _ => null,
            };
        }

        return property switch
        {
            SortingProperty.Name => SortColumn.Name,
            SortingProperty.Date => SortColumn.Modified,
            SortingProperty.Type => SortColumn.Type,
            SortingProperty.Size => SortColumn.Size,
            _ => null,
        };
    }
}
