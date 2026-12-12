namespace ADB_Explorer.Models;

/// <summary>The Operations page's columns.</summary>
public enum FileOpColumnType
{
    OpType,
    FileName,
    Progress,
    Source,
    Dest,
    TimeStamp,
    Device,
}

/// <summary>A column's saved visibility, display index and width.</summary>
public record struct FileOpColumnState(
    FileOpColumnType Type,
    bool? IsChecked,
    int Index,
    double Width)
{
    public static string TypeString(FileOpColumnType columnType) => columnType switch
    {
        FileOpColumnType.OpType => Strings.Resources.S_COLUMN_OP_TYPE,
        FileOpColumnType.FileName => Strings.Resources.S_COLUMN_FILE_NAME,
        FileOpColumnType.Progress => Strings.Resources.S_COLUMN_PROGRESS,
        FileOpColumnType.Source => Strings.Resources.S_COLUMN_SOURCE,
        FileOpColumnType.Dest => Strings.Resources.S_COLUMN_DESTINATION,
        FileOpColumnType.TimeStamp => Strings.Resources.S_COLUMN_ADDED,
        FileOpColumnType.Device => Strings.Resources.S_SETTINGS_GROUP_DEVICE,
        _ => throw new NotSupportedException(),
    };

    /// <summary>The saved state of a column, if any.</summary>
    public static FileOpColumnState? Retrieve(FileOpColumnType type)
    {
        // A settings file can have it as null
        var saved = CoreData.Settings.FileOpColumns ?? [];
        var i = Array.FindIndex(saved, s => s.Type == type);

        return i >= 0 ? saved[i] : null;
    }
}
