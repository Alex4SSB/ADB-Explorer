namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Questions the view-model asks the user; the window shows them as dialogs.</summary>
public interface IUserPrompts
{
    /// <returns>The text entered, or null when cancelled.</returns>
    Task<string?> AskTextAsync(string title, string initialText, string confirmText);

    Task<bool> ConfirmAsync(string title, string message, string confirmText);
}
