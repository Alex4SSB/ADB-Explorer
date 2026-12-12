using System.Globalization;
using ADB_Explorer.Helpers;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.Models;

/// <summary>
/// A tab, or a split view's second pane, as <see cref="ExplorerTabsBase{TPane}"/> arranges them: the split links
/// and the tab strip's label. Each app's own pane type derives from it with itself as <typeparamref name="TPane"/>.
/// </summary>
public abstract class ExplorerPane<TPane> : ExplorerTabState
    where TPane : ExplorerPane<TPane>
{
    protected ExplorerPane(FileListBase files)
        : base(files)
    { }

    /// <summary>The second pane shown beside this tab's own while it is in split view, else null.</summary>
    public TPane? SplitInstance
    {
        get;
        set
        {
            if (!FieldHelper.TrySet(ref field, value))
                return;

            NotifyTabLabelChanged();
        }
    }

    /// <summary>Whether this tab's split view has its panes one above the other instead of side by side.</summary>
    public bool IsSplitStacked { get; set; }

    /// <summary>For a split view's second pane, the tab that hosts it; null for a tab's own instance.</summary>
    public TPane? SplitOwner { get; set; }

    /// <summary>The tab this instance belongs to - itself, unless it is a split view's second pane.</summary>
    public TPane OwningTab => SplitOwner ?? (TPane)this;

    /// <summary>The pane last focused in this tab, restored when the tab is switched back to.</summary>
    public TPane? LastFocusedPane { get; set; }

    /// <summary>Whether labels are laid out right to left; the Windows app reads its own language setting.</summary>
    protected virtual bool IsRightToLeft => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>Tab-strip label: this pane's own label, joined with the split view's second
    /// pane's label (" | ") while the tab is split.</summary>
    public string TabDisplayName
    {
        get
        {
            if (SplitInstance is not { } split)
            {
                if (IsRightToLeft)
                    return TextDirection.GuardLtrInRtl(OwnDisplayName);

                return OwnDisplayName;
            }

            // In right-to-left the first pane is on the right; the marks make even left-to-right names read from there.
            if (IsRightToLeft)
                return $"{TextDirection.GuardLtrInRtl(OwnDisplayName)}{TextDirection.RTL_MARK} | {TextDirection.RTL_MARK}{TextDirection.GuardLtrInRtl(split.OwnDisplayName)}";

            return $"{OwnDisplayName} | {split.OwnDisplayName}";
        }
    }

    /// <summary>This pane's label: whatever the nav tree would show for this same node - the device
    /// name for drive view, a drive's own name (Internal storage, SD card...) for its root, this
    /// tab's current folder name for a plain path, or a placeholder before it has navigated anywhere.</summary>
    public string OwnDisplayName
    {
        get
        {
            if (OwnLabelOverride is { } label)
                return label;

            if (ShownLocation is not { } location)
                return EffectiveDevice?.Name ?? Strings.Resources.S_NEW_TAB;

            if (location.IsPage)
                return location.DisplayName;

            // "Search results in" the folder searched, as the navigation box says
            if (location.Location is Navigation.SpecialLocation.SearchMode)
                return location.GetBreadcrumbLabel(EffectiveDevice);

            if (location.Location is Navigation.SpecialLocation.DriveView)
                return EffectiveDevice?.Name ?? location.GetHistoryName(EffectiveDevice);

            if (string.IsNullOrEmpty(location.Path))
                return location.GetHistoryName(EffectiveDevice);

            if (location.Path == AdbExplorerConst.RECYCLE_PATH)
                return AbstractDrive.GetDriveDisplayName(AbstractDrive.DriveType.Trash);

            if (EffectiveDevice?.Drives.FirstOrDefault(d => d.Path == location.Path) is { } drive)
                return drive.DisplayName;

            return NavigationTreeNode.FolderDisplayName(location.Path, EffectiveDevice?.ID);
        }
    }

    public override void NotifyEffectiveDeviceChanged()
    {
        base.NotifyEffectiveDeviceChanged();
        NotifyOwnerTabChanged();
    }

    /// <summary>Call after navigating this tab's <see cref="ExplorerTabState.History"/> so the tab strip refreshes.</summary>
    public override void NotifyTabChanged()
    {
        base.NotifyTabChanged();
        NotifyTabLabelChanged();
        NotifyOwnerTabChanged();
    }

    /// <summary>A label the app shows instead of the location's, as a folder's search results.</summary>
    protected virtual string? OwnLabelOverride => null;

    /// <summary>The label changed; the Windows app also refreshes its tooltip here.</summary>
    public virtual void NotifyTabLabelChanged() => OnPropertyChanged(nameof(TabDisplayName));

    /// <summary>A split view's second pane feeds its tab's merged label, so the tab refreshes too.</summary>
    private void NotifyOwnerTabChanged() => SplitOwner?.NotifyTabLabelChanged();
}
