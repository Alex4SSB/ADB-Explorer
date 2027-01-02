using ADB_Explorer.AvaloniaUI.Models;
namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Questions the view-model asks the user; the window shows them as dialogs.</summary>
public interface IUserPrompts
{
    /// <returns>The text entered, or null when cancelled.</returns>
    Task<string?> AskTextAsync(string title, string initialText, string confirmText);

    /// <summary>Cancel dismisses it unless <paramref name="closeText"/> names the button, as the notices' Close.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, string? closeText = null);

    /// <summary>A confirmation with a second choice; no <paramref name="secondaryText"/> shows only the first.</summary>
    Task<PromptChoice> ChooseAsync(string title, string message, string primaryText, string? secondaryText);

    Task ShowMessageAsync(string title, string message);

    /// <summary>The Windows app's conflict dialogs: replace, skip, or decide for each item whose name is taken.</summary>
    /// <returns>The names to replace (the rest are skipped), or null when cancelled.</returns>
    Task<IReadOnlySet<string>?> ResolveConflictsAsync(string sourcePath, string destinationPath, IReadOnlyList<ADB_Explorer.Helpers.ConflictComparisonInfo> conflicts);

    /// <returns>The local folder (or file, with <paramref name="file"/>) picked, or null when cancelled.</returns>
    Task<string?> PickPathAsync(string title, bool file, (string Name, string Pattern)? type = null);

    /// <returns>The local files (or folders, without <paramref name="files"/>) picked; empty when cancelled.</returns>
    Task<IReadOnlyList<string>> PickPathsAsync(string title, bool files);

    /// <returns>A new or existing local file to add to, or null when cancelled.</returns>
    Task<string?> PickSavePathAsync(string title, string suggestedName);

    Task CopyTextAsync(string text);

    /// <summary>Puts the picture in <paramref name="image"/> on the clipboard; false when it can't be decoded.</summary>
    Task<bool> CopyImageAsync(Stream image);

    /// <summary>Saves the clipboard's picture as a PNG; false when there's none.</summary>
    Task<bool> SaveClipboardImageAsync(string path);

    /// <summary>Changes the file list's selection, for the toolbar's select all / none / invert.</summary>
    void ChangeSelection(SelectionChange change);

    /// <summary>Selects just this row of the file list.</summary>
    void SelectOnly(FileItem item);
}

public enum PromptChoice
{
    Cancel,
    Primary,
    Secondary,
}

public enum SelectionChange
{
    All,
    None,
    Invert,
}
