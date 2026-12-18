using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// The file list's view size, as the Windows app's View menu: Details, Content, or Medium, Large and
/// Extra large icons. Each folder keeps its own size, and search results show as Content.
/// </summary>
public sealed partial class ExplorerPaneViewModel
{
    /// <summary>The size used when folders don't keep their own, or for a folder that has none.</summary>
    private ThumbnailSize _browseThumbsSize = ThumbnailSize.Disabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsView))]
    [NotifyPropertyChangedFor(nameof(IsContentView))]
    [NotifyPropertyChangedFor(nameof(IsIconView))]
    public partial ThumbnailSize ThumbsSize { get; set; } = ThumbnailSize.Disabled;

    public bool IsDetailsView => ThumbsSize is ThumbnailSize.Disabled or ThumbnailSize.Tiles;

    public bool IsContentView => ThumbsSize is ThumbnailSize.Content;

    public bool IsIconView => ThumbsSize >= ThumbnailSize.Medium;

    /// <summary>The sizes the View menu offers, in its order.</summary>
    public static IReadOnlyList<ThumbnailSize> ViewSizes { get; } =
        [ThumbnailSize.ExtraLarge, ThumbnailSize.Large, ThumbnailSize.Medium, ThumbnailSize.Content, ThumbnailSize.Disabled];

    /// <summary>The drives view and the recycle bin keep their own layouts; sizes need thumbnails on, as in the Windows app.</summary>
    public bool CanChangeViewSize => HasViewSize && ThumbnailLoader.IsEnabled;

    private bool HasViewSize => !IsDrivesView && !IsRecycleBin;

    partial void OnIsSearchModeChanged(bool value) => ApplyLocationThumbSize();

    [RelayCommand]
    private void SetViewSize(ThumbnailSize size)
    {
        if (!CanChangeViewSize)
            return;

        ThumbsSize = size;

        // A search's size applies to the search only, never to a folder or the fallback
        if (IsSearchLike)
            return;

        if (CoreData.Settings.ThumbSizePerLocation)
            CoreData.Settings.LocationThumbSize[CurrentPath] = size;

        _browseThumbsSize = size;
    }

    private void ApplyLocationThumbSize()
    {
        OnPropertyChanged(nameof(CanChangeViewSize));

        if (IsSearchLike)
        {
            ThumbsSize = ThumbnailSize.Content;
            return;
        }

        if (!HasViewSize)
        {
            ThumbsSize = ThumbnailSize.Disabled;
            return;
        }

        if (!CoreData.Settings.ThumbSizePerLocation)
        {
            ThumbsSize = _browseThumbsSize;
            return;
        }

        ThumbsSize = CoreData.Settings.LocationThumbSize.GetValueOrDefault(CurrentPath, ThumbnailSize.Disabled);
    }
}
