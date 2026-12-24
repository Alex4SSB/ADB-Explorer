using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Paste image, as the Windows app's: a picture on the system clipboard becomes a PNG file, named inline in the open folder.</summary>
public sealed partial class ExplorerPaneViewModel
{
    /// <summary>The new image row being named inline, and its local copy.</summary>
    private (FileItem Item, string StagingPath)? _pendingImage;

    /// <summary>Paste would paste a picture: there's one on the clipboard, no copied files, and the folder takes new items.</summary>
    private bool IsPastingImage
        => !PasteSource.HasClipboardFiles && ClipboardImage.CanPaste(Actions, _host.HasSystemClipboardImage, ActionDevice);

    /// <summary>Paste's icon, which tells that it pastes a picture.</summary>
    public ComposedIcon PasteIcon => IsPastingImage ? ComposedIcons.ClipboardImage : ComposedIcons.Paste;

    private async Task PasteImage(LogicalDeviceViewModel device)
    {
        var (folder, listing) = PasteTarget(device);
        var stagingPath = ClipboardImage.NewStagingFile();
        if (Prompts is null || !await Prompts.SaveClipboardImageAsync(stagingPath))
        {
            ClipboardImage.DeleteStagingFile(stagingPath);
            return;
        }

        if (!NavigationTreeNode.PathsEqual(folder, CurrentPath))
        {
            // No row to name there, so it goes with the name it's given
            var names = await FolderNames(device, folder, listing);
            PushImage(device, stagingPath, folder, ClipboardImage.FileName(names));
            return;
        }

        var name = ClipboardImage.FileName(_listing.Select(i => i.Name));
        var item = new FileItem(name, ChildPath(CurrentPath, name), FileKind.File, AbstractFile.FileType.File, null, null) { IsTemp = true };
        ClipboardImage.DeleteStagingFile(_pendingImage?.StagingPath);
        _pendingImage = (item, stagingPath);
        ThumbnailLoader.ShowPreview(item, stagingPath);
        AddNewRow(item);
    }

    /// <summary>The local copy of a new image row's picture, once; null for any other row.</summary>
    private string? TakePendingImage(FileItem item)
    {
        if (_pendingImage is not { } pending || pending.Item != item)
            return null;

        _pendingImage = null;

        return pending.StagingPath;
    }

    private void PushImage(LogicalDeviceViewModel device, string stagingPath, string folder, string name)
    {
        // It's pushed under its local name
        var source = ClipboardImage.NameStagingFile(stagingPath, name);
        FileClassBase file = new(name, ChildPath(folder, name), AbstractFile.FileType.File);
        _ = PushPaths(device, [source], folder, listing: [], push => ClipboardImage.FinishWith(push, device, file, source, localFile =>
        {
            File.Copy(source, localFile, overwrite: true);

            return ThumbnailLoader.ResolutionOf(localFile);
        }));
    }
}
