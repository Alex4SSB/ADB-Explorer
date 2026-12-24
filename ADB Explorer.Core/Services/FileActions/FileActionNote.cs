namespace ADB_Explorer.Services;

/// <summary>Why a selection or the copied items can't be pulled or pasted, or what changes when they are: the status bar's warning icon.</summary>
public readonly record struct FileActionNote(string Text, bool IsError)
{
    public static IReadOnlyList<FileActionNote> Of(FileActionsEnableBase actions, bool hasSelection)
    {
        List<FileActionNote> notes = [];

        void Add(bool applies, string text, bool isError = false)
        {
            if (applies)
                notes.Add(new(text, isError));
        }

        var illegalOnWindows = actions.IsSelectionIllegalOnWindows;
        var illegalNaming = actions.IsSelectionIllegalNaming;

        Add(actions.IsCurrentLocationReadOnly, Strings.Resources.S_POPUP_LOCATION_READ_ONLY);
        Add(hasSelection && actions.IsSelectionFuseProtectedAndroidRoot, Strings.Resources.S_POPUP_SELECTED_ANDROID_PROTECTED);
        Add(hasSelection && illegalOnWindows && !illegalNaming, Strings.Resources.S_POPUP_SELECTED_WINDOWS_NAMING);
        Add(hasSelection && actions.IsSelectionRenamedOnTarget, Strings.Resources.S_POPUP_SELECTED_RENAMED);
        Add(hasSelection && actions.IsSelectionIllegalOnWinRoot && !illegalOnWindows, Strings.Resources.S_POPUP_SELECTED_DRIVE_ROOT);
        Add(hasSelection && illegalNaming, Strings.Resources.S_POPUP_SELECTED_RESTRICTED_NAMING);
        Add(actions.IsPastingIllegalNaming, Strings.Resources.S_POPUP_COPIED_RESTRICTED_NAMING, isError: true);
        Add(actions.IsPastingRenamed, Strings.Resources.S_POPUP_COPIED_RENAMED);
        Add(hasSelection && !actions.IsRegularItem, Strings.Resources.S_POPUP_NON_FILE, isError: true);

        return notes;
    }
}
