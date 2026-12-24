using ADB_Explorer.Services;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>A row's thumbnail and its loading state. A reference, so copies of the row made with <c>with</c> share it.</summary>
public sealed partial class ThumbnailSlot : ObservableObject, IBudgetedImage
{
    /// <summary>The views showing it now.</summary>
    internal int Viewers { get; set; }

    public LinkedListNode<ImageBudget.Entry>? BudgetNode { get; set; }

    public bool TryReleaseImage()
    {
        if (Viewers > 0)
            return false;

        // Unset first: the next request then loads it again
        LoadedSize = LoadingSize = default;
        Image = null;

        return true;
    }

    [ObservableProperty]
    public partial Bitmap? Image { get; set; }

    /// <summary>The thumbnail is a video's, which gets a play mark as in the Windows app.</summary>
    [ObservableProperty]
    public partial bool IsVideo { get; set; }

    /// <summary>The size <see cref="Image"/> was decoded for.</summary>
    internal ThumbnailSize LoadedSize { get; set; }

    /// <summary>The image or video data of <see cref="Image"/>; null while there's no thumbnail.</summary>
    [ObservableProperty]
    public partial ThumbnailInfo? Info { get; set; }

    /// <summary>The largest size asked for so far; a smaller one is served by it.</summary>
    internal ThumbnailSize LoadingSize { get; set; }

    internal CancellationTokenSource? Cts { get; set; }

    internal Action<string, string>? UpdatedHandler { get; set; }
}
