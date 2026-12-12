using Avalonia.Controls;
using Avalonia.Interactivity;
using FluentAvalonia.UI.Controls;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The Windows app's conflict choice: replace, skip, or decide for each file.</summary>
public partial class ConflictResolutionView : UserControl
{
    public enum Resolution
    {
        Replace,
        Skip,
        PerFile,
    }

    public string Message { get; }
    public string ReplaceText { get; }
    public string SkipText { get; }
    public string DecideText { get; }

    /// <summary>The option picked; a dialog closed by its primary button (as UI tests do) means replace.</summary>
    public Resolution Choice { get; private set; } = Resolution.Replace;

    public FAContentDialog? Host { get; set; }

    public ConflictResolutionView() : this("", 0)
    {
    }

    public ConflictResolutionView(string message, int count)
    {
        Message = message;
        ReplaceText = Strings.Plurals.ReplaceFilesInDestination(count);
        SkipText = Strings.Plurals.SkipFiles(count);
        DecideText = Strings.Plurals.DecideForEachFile(count);
        DataContext = this;
        InitializeComponent();
    }

    /// <summary>Picks an option and closes the dialog, as its card does.</summary>
    public void Pick(Resolution choice)
    {
        Choice = choice;
        Host?.Hide(FAContentDialogResult.Primary);
    }

    private void OnReplace(object? sender, RoutedEventArgs e) => Pick(Resolution.Replace);

    private void OnSkip(object? sender, RoutedEventArgs e) => Pick(Resolution.Skip);

    private void OnDecide(object? sender, RoutedEventArgs e) => Pick(Resolution.PerFile);
}
