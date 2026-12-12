namespace ADB_Explorer.Models;

public class FileOpColumnConfig : ObservableObject
{
    /// <summary>
    /// Shared count of visible columns — used to drive <see cref="IsEnabled"/>.
    /// Updated by <see cref="ViewModels.Pages.OperationsViewModel.UpdateCheckedColumns"/>.
    /// </summary>
    public static ObservableProperty<int> CheckedColumnsCount { get; } = new();

    #region Full properties

    private bool? _isChecked;
    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                if (_column is not null)
                    _column.Visibility = VisibilityHelper.Visible(value);
            }
        }
    }

    private int _index;
    public int Index
    {
        get => _index;
        set
        {
            if (SetProperty(ref _index, value))
            {
                if (_column is not null && value >= 0)
                    _column.DisplayIndex = value;
            }
        }
    }

    private double _columnWidth;
    public double ColumnWidth
    {
        get => _columnWidth;
        set => FieldHelper.TrySet(ref _columnWidth, value);
    }

    #endregion

    #region Read-only properties

    public FileOpColumnType Type { get; }

    public string Name => FileOpColumnState.TypeString(Type);

    public bool IsEnabled => IsChecked is false || CheckedColumnsCount > 1;

    public DataGridColumn? Column => _column;

    #endregion

    private DataGridColumn? _column;

    public void AssignColumn(DataGridColumn col)
    {
        _column = col;
        col.Visibility = VisibilityHelper.Visible(IsChecked);

        if (ColumnWidth > 0)
            col.Width = ColumnWidth;

        if (_index >= 0)
            col.DisplayIndex = _index;
    }

    public FileOpColumnConfig(FileOpColumnType type, int defaultIndex, double defaultWidth = 0, bool visibleByDefault = true, double? constWidth = null)
    {
        Type = type;

        bool isChecked = visibleByDefault;
        int idx = defaultIndex;
        double width = defaultWidth;

        if (FileOpColumnState.Retrieve(Type) is FileOpColumnState saved)
        {
            isChecked = saved.IsChecked ?? visibleByDefault;
            idx = saved.Index >= 0 ? saved.Index : defaultIndex;
            // Width is not restored for const-width columns
            if (constWidth is null && saved.Width > 0)
                width = saved.Width;
        }

        _isChecked = isChecked;
        _index = idx;
        _columnWidth = constWidth ?? width;

        CheckedColumnsCount.PropertyChanged += (_, _) => OnPropertyChanged(nameof(IsEnabled));
    }
}
