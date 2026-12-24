using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// A column of the page, as the Windows app's FileOpColumnConfig: shown, display index and width,
/// restored from and saved to <see cref="AppSettingsBase.FileOpColumns"/>.
/// </summary>
public sealed partial class OperationColumn : ObservableObject
{
    public const double MinWidth = 40;

    public FileOpColumnType Type { get; }

    public string Name => FileOpColumnState.TypeString(Type);

    /// <summary>The type column keeps its width, as in the Windows app.</summary>
    public bool CanResize { get; }

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    public partial int Index { get; set; }

    [ObservableProperty]
    public partial double Width { get; set; }

    public OperationColumn(FileOpColumnType type, int defaultIndex, double defaultWidth = 0, bool visibleByDefault = true, double? constWidth = null)
    {
        Type = type;
        CanResize = constWidth is null;
        IsVisible = visibleByDefault;
        Index = defaultIndex;
        Width = constWidth ?? defaultWidth;

        if (FileOpColumnState.Retrieve(type) is not { } saved)
            return;

        IsVisible = saved.IsChecked ?? visibleByDefault;

        if (saved.Index >= 0)
            Index = saved.Index;

        if (constWidth is null && saved.Width > 0)
            Width = saved.Width;
    }

    public FileOpColumnState State => new(Type, IsVisible, Index, Width);
}

/// <summary>The page's columns and its source and destination links.</summary>
public sealed partial class OperationsPageViewModel
{
    // The Windows app's defaults
    public OperationColumn TypeColumn { get; } = new(FileOpColumnType.OpType, defaultIndex: 0, constWidth: 50);

    public OperationColumn NameColumn { get; } = new(FileOpColumnType.FileName, defaultIndex: 1, defaultWidth: 250);

    public OperationColumn ProgressColumn { get; } = new(FileOpColumnType.Progress, defaultIndex: 2, defaultWidth: 180);

    public OperationColumn SourceColumn { get; } = new(FileOpColumnType.Source, defaultIndex: 3, defaultWidth: 200);

    public OperationColumn TargetColumn { get; } = new(FileOpColumnType.Dest, defaultIndex: 4, defaultWidth: 200);

    public OperationColumn AddedColumn { get; } = new(FileOpColumnType.TimeStamp, defaultIndex: 5, defaultWidth: 70);

    public OperationColumn DeviceColumn { get; } = new(FileOpColumnType.Device, defaultIndex: 6, defaultWidth: 100, visibleByDefault: false);

    public IReadOnlyList<OperationColumn> Columns => [TypeColumn, NameColumn, ProgressColumn, SourceColumn, TargetColumn, AddedColumn, DeviceColumn];

    /// <summary>The last shown column can't be hidden, as in the Windows app.</summary>
    public bool CanHide(OperationColumn column) => !column.IsVisible || Columns.Count(c => c.IsVisible) > 1;

    private void InitColumns()
    {
        foreach (var column in Columns)
        {
            column.PropertyChanged += (_, _) => StoreColumns();
        }
    }

    private void StoreColumns() => CoreData.Settings.FileOpColumns = [.. Columns.Select(c => c.State)];

    public void ResizeColumn(OperationColumn column, double delta)
    {
        if (column.CanResize)
            column.Width = Math.Max(OperationColumn.MinWidth, column.Width + delta);
    }

    /// <summary>Moves a column to another's display index, shifting those between, as a DataGrid's column drag.</summary>
    public void MoveColumn(OperationColumn column, int index)
    {
        var ordered = Columns.OrderBy(c => c.Index).ToList();
        ordered.Remove(column);
        ordered.Insert(Math.Clamp(index, 0, ordered.Count), column);

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].Index = i;
        }
    }

    /// <summary>Opens a device folder in the explorer, set by the window.</summary>
    public Action<LogicalDeviceViewModel, string>? OpenOnDevice { get; set; }

    /// <summary>Opens a folder of this computer, set by the view.</summary>
    public Action<string>? OpenLocal { get; set; }

    [RelayCommand]
    private void OpenSource(TransferOperation? operation)
    {
        if (operation is not null)
            Open(operation, operation.FilePath.FullPath, operation.IsSourceOnDevice);
    }

    [RelayCommand]
    private void OpenTarget(TransferOperation? operation)
    {
        if (operation is not null)
            Open(operation, operation.TargetPath.FullPath, operation.IsTargetOnDevice, operation.TargetDevice);
    }

    private void Open(TransferOperation operation, string path, bool onDevice, LogicalDeviceViewModel? targetDevice = null)
    {
        if (string.IsNullOrEmpty(path))
            return;

        if (onDevice)
            OpenOnDevice?.Invoke(targetDevice ?? operation.Device, path);
        else
            OpenLocal?.Invoke(path);
    }
}
