namespace ADB_Explorer.Models;

/// <summary>The Windows app's pages, icons and menu items for <see cref="AdbLocation"/>.</summary>
public static class AdbLocationVisuals
{
    private static readonly Dictionary<Navigation.SpecialLocation, (Type Page, AppIcon Icon)> Pages = new()
    {
        { Navigation.SpecialLocation.Devices, (typeof(DevicesPage), AppIcon.PhoneTablet) },
        { Navigation.SpecialLocation.Settings, (typeof(SettingsPage), AppIcon.Settings) },
        { Navigation.SpecialLocation.Terminal, (typeof(TerminalPage), AppIcon.Console) },
        { Navigation.SpecialLocation.Operations, (typeof(OperationsPage), AppIcon.ClipboardTasks) },
        { Navigation.SpecialLocation.Log, (typeof(LogPage), AppIcon.BulletList) },
    };

    extension(AdbLocation location)
    {
        /// <summary>The app page this location stands for, or null for a folder / drive location (shown by the Explorer page).</summary>
        public Type? PageType => Pages.TryGetValue(location.Location, out var page) ? page.Page : null;

        public BaseIcon? Icon => location.GetIcon(Data.ActiveDevice);

        /// <summary>Same as <see cref="Icon"/>, against an explicit device instead of the app-wide
        /// current one - for chrome (e.g. the tab strip) that renders a location for a tab that
        /// isn't necessarily the active one.</summary>
        public BaseIcon? GetIcon(LogicalDeviceViewModel? device)
        {
            device = location.DeviceFor(device);

            if (Pages.TryGetValue(location.Location, out var page))
                return new BaseIcon(page.Icon, 16);

            if (location.Location is Navigation.SpecialLocation.SearchMode)
                return new BaseIcon(FileIconProvider.GetSearchIcon(16), 16);

            if (location.Location is Navigation.SpecialLocation.DriveView)
                return new BaseIcon(FileIconProvider.GetPhoneIcon(16), 16);

            const int size = 16;
            var lookupKey = !string.IsNullOrEmpty(location.Path)
                ? location.Path
                : location.Location is not Navigation.SpecialLocation.None
                    ? Navigation.StringFromLocation(location.Location)
                    : null;

            if (lookupKey is not null && AdbExplorerConst.DRIVE_TYPES.TryGetValue(lookupKey, out var driveType))
            {
                var trashEmpty = driveType is AbstractDrive.DriveType.Trash
                    && TrashHelper.GetTrashDrive(device)?.ItemsCount is null or <= 0;

                return DriveVisuals.GetDriveIcon(driveType, size, trashEmpty);
            }

            var drive = device?.Drives.FirstOrDefault(d => d.Path == location.Path);
            return drive?.GetIcon(size);
        }

        /// <summary><see cref="GetIcon"/>, falling back for a plain folder to the same special-folder-aware icon the Explorer list uses.</summary>
        public BaseIcon? GetIconOrFolderIcon(LogicalDeviceViewModel? device)
        {
            if (location.GetIcon(device) is { } icon)
                return icon;

            if (string.IsNullOrEmpty(location.Path))
                return null;

            var bitmap = NavigationTreeNode.FolderIcon(location.Path, location.DeviceFor(device)?.ID);
            return bitmap is null ? null : new BaseIcon(bitmap, 16);
        }

        public SubMenu IconSubMenu => location.GetIconSubMenu(Data.ActiveDevice);

        /// <summary>Same as <see cref="IconSubMenu"/>, against an explicit device - see <see cref="GetIcon"/>.</summary>
        public SubMenu GetIconSubMenu(LogicalDeviceViewModel? device, bool includeDevice = false)
        {
            var name = location.GetHistoryName(device);
            if (includeDevice && !location.IsPage && location.DeviceFor(device) is { } owner)
                name = $"{name} - {owner.Name}";

            return new LocationSubMenu(new FileAction(FileAction.FileActionType.None, new(() => true, () => Data.RequestNavigation(location)), name), location.GetIconOrFolderIcon(device));
        }

        public SubMenu ExcessSubMenu => location.GetExcessSubMenu(Data.ActiveDevice);

        /// <summary>Same as <see cref="ExcessSubMenu"/>, against an explicit device - see <see cref="GetIcon"/>.</summary>
        public SubMenu GetExcessSubMenu(LogicalDeviceViewModel? device) =>
            new LocationSubMenu(new FileAction(FileAction.FileActionType.None, new(() => true, () => Data.RequestNavigation(location)), location.GetNavigationName(device)), location.GetIconOrFolderIcon(device));

        public TextMenu NameSubMenu => location.GetNameSubMenu(Data.ActiveDevice);

        /// <summary>Same as <see cref="NameSubMenu"/>, against an explicit device - see <see cref="GetIcon"/>.</summary>
        public TextMenu GetNameSubMenu(LogicalDeviceViewModel? device) =>
            new TextMenu(new FileAction(FileAction.FileActionType.None, new(() => true, () => Data.RequestNavigation(location)), location.GetBreadcrumbLabel(device)))
            {
                Location = location,
            };
    }

    extension(AdbLocation)
    {
        public static AdbLocation? ForPage(Type? pageType)
        {
            foreach (var (location, page) in Pages)
            {
                if (page.Page == pageType)
                    return new(location);
            }

            return null;
        }
    }
}

public class NavHistory : Navigation
{
    /// <summary>Delegates to the active instance's own history — was static state directly.</summary>
    private static InstanceNavHistory Instance => Data.ActiveExplorerInstance.History;

    public static List<AdbLocation> PathHistory => Instance.PathHistory;

    public static ObservableProperty<IEnumerable<SubMenu>> MenuHistory => Instance.MenuHistory;

    /// <summary>Rebuilds history menu icons, e.g. after the recycle bin's empty/full state changes.</summary>
    public static void RefreshMenuHistory() => Instance.RefreshMenuHistory();

    /// <summary>Returns and clears the path to select after a back-navigation completes.</summary>
    public static string? TakePendingSelectionPath() => Instance.TakePendingSelectionPath();

    public static FileClass? FindBackNavigationItem(string path)
    {
        if (Data.DirList!.FileList.FirstOrDefault(item => item.FullPath == path) is { } exact)
            return exact;

        var deviceId = Data.ActiveDevice?.ID;
        if (deviceId is null || ArchivePath.IsArchivePath(Data.CurrentPath, deviceId))
            return null;

        if (!ArchivePath.IsArchivePath(path, deviceId))
            return null;

        var archivePath = ArchivePath.GetArchivePath(path, deviceId);
        return Data.DirList!.FileList.FirstOrDefault(item => item.FullPath == archivePath);
    }

    public static bool BackAvailable => Instance.BackAvailable;
    public static bool ForwardAvailable => Instance.ForwardAvailable;

    public static bool NavigationAvailable(SpecialLocation direction) => direction switch
    {
        SpecialLocation.Back => BackAvailable,
        SpecialLocation.Forward => ForwardAvailable,
        _ => throw new ArgumentException("Only Back & Forward navigation is accepted"),
    };

    public static bool NavigateBF(SpecialLocation direction)
    {
        if (direction is not SpecialLocation.Back and not SpecialLocation.Forward)
            throw new ArgumentException("Only Back & Forward navigation is accepted");

        if (!NavigationAvailable(direction))
            return false;

        var fileAction = direction is SpecialLocation.Forward
            ? FileAction.FileActionType.Forward
            : FileAction.FileActionType.Back;
        var command = AppActions.List.First(action => action.Name == fileAction).Command.Command as CommandHandler;

        Data.RequestNavigation(new(direction));
        command.OnExecute.Value ^= true;

        return true;
    }

    public static AdbLocation GoBack() => Instance.GoBack();

    public static AdbLocation GoForward() => Instance.GoForward();

    public static AdbLocation Current => Instance.Current;

    public static void Navigate(string path) => Instance.Navigate(path);

    public static void Navigate(SpecialLocation location) => Instance.Navigate(location);

    /// <summary>
    /// For any non back / forward navigation
    /// </summary>
    /// <param name="path"></param>
    public static void Navigate(AdbLocation path) => Instance.Navigate(path);

    public static void Reset() => Instance.Reset();
}
