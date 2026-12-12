namespace ADB_Explorer.Models;

public abstract class Navigation
{
    public enum SpecialLocation
    {
        None,
        DriveView,
        Back,
        Forward,
        Up,
        RecycleBin,
        PackageDrive,
        SearchMode,
        devNull,
        Unknown,
        Devices,
        Settings,
        Terminal,
        Operations,
        Log,
        /// <summary>Files handed to the Windows shell (dragged or copied out), with no folder of ours to show.</summary>
        Windows,
    }

    public static string StringFromLocation(SpecialLocation location) =>
        $"[{Enum.GetName(location)}]";

    public static SpecialLocation LocationFromString(string? location)
    {
        if (location is string loc && loc.EndsWith(']') && loc.StartsWith('[') && Enum.TryParse<SpecialLocation>(loc.Trim('[', ']'), out var result))
        {
            return result;
        }
        
        return SpecialLocation.None;
    }
}
