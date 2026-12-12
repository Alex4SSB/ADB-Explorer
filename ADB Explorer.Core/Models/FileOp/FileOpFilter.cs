namespace ADB_Explorer.Models;

public static class FileOpFilters
{
    public static List<FileOpFilter> FilterList
    {
        get
        {
            if (field is null)
            {
                var filterTypes = Enum.GetValues<FileOpFilter.FilterType>().Where(f => f is not FileOpFilter.FilterType.Running);
                if (CoreData.Settings.FileOpFilters.Length == 0)
                    CoreData.Settings.FileOpFilters = [.. filterTypes];

                field = [.. filterTypes.Select(f => new FileOpFilter(f))];

                UpdateCheckedFilters();
            }

            return field;
        }
    } = null;

    public static ObservableProperty<int> CheckedFilterCount { get; private set; } = new() { Value = -1 };

    /// <summary>Whether the Operations page shows an operation in this state; the defaults (all on) are stored first if none are.</summary>
    public static bool Includes(FileOpFilter.FilterType type)
    {
        _ = FilterList;

        return CoreData.Settings.FileOpFilters.Contains(type);
    }

    public static void UpdateCheckedFilters() =>
        CheckedFilterCount.Value = FilterList.Count(col => col.IsChecked is true);
}

public class FileOpFilter : ObservableObject
{
    public enum FilterType
    {
        Running,
        Pending,
        Completed,
        Validated,
        Failed,
        Canceled,
        Previous,
    }

    private bool _isChecked = true;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                var filters = CoreData.Settings.FileOpFilters.Where(f => f != Type);
                if (value)
                    filters = [.. filters, Type];

                CoreData.Settings.FileOpFilters = [.. filters];

                if (FileOpFilters.CheckedFilterCount > 0)
                    FileOpFilters.UpdateCheckedFilters();
            }
        }
    }

    public static string GetFilterName(FilterType filterType)
        => filterType switch
    {
        FilterType.Running => "",
        FilterType.Pending => Strings.Resources.S_FILEOP_WAITING,
        FilterType.Completed => Strings.Resources.S_FILEOP_COMPLETED,
        FilterType.Validated => Strings.Resources.S_FILEOP_VALIDATED,
        FilterType.Failed => Strings.Resources.S_FILEOP_FAILED,
        FilterType.Canceled => Strings.Resources.S_FILEOP_CANCELED,
        FilterType.Previous => Strings.Resources.S_FILEOP_PREVIOUS,
        _ => throw new NotSupportedException()
    };

    public string Name => GetFilterName(Type);

    public FilterType Type { get; }

    public bool IsEnabled => !IsChecked || FileOpFilters.CheckedFilterCount > 1;

    public FileOpFilter(FilterType type)
    {
        Type = type;

        IsChecked = CoreData.Settings.FileOpFilters.Contains(type);

        FileOpFilters.CheckedFilterCount.PropertyChanged += (sender, e) => OnPropertyChanged(nameof(IsEnabled));
    }
}
