namespace ADB_Explorer.Helpers;

/// <summary>Drive icons for the Windows app, kept out of the shared drive view-models.</summary>
public static class DriveVisuals
{
    public static BaseIcon? GetDriveIcon(AbstractDrive.DriveType type, double size = 32, bool trashEmpty = false, int? pixelSize = null)
    {
        if (type is AbstractDrive.DriveType.Unknown)
            return null;

        return new(FileIconProvider.GetDriveIcon(type, pixelSize ?? (int)size, trashEmpty), size);
    }

    extension(DriveViewModel drive)
    {
        /// <summary>
        /// Same DLL-extracted icon shown in the details pane / navigation tree, displayed at <paramref name="size"/>
        /// pixels but read at <paramref name="pixelSize"/> (defaults to <paramref name="size"/>) for crisp scaling.
        /// </summary>
        public BaseIcon? GetIcon(double size = 32, int? pixelSize = null)
            => GetDriveIcon(drive.Type, size, drive.IsTrashEmpty, pixelSize);

        /// <summary>The drive's icon at the size a dragged file's image is.</summary>
        public BitmapSource DragImage => FileIconProvider.GetDriveIcon(drive.Type, 120, drive.IsTrashEmpty);
    }
}
