using ADB_Explorer.Services;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The Windows app's crash dialog: what failed, then Send Report or Dismiss, and the send's outcome.</summary>
public partial class MainWindow
{
    /// <summary>Shows the crash and, when the user picks Send Report, sends it.</summary>
    public async Task ShowCrashDialogAsync(Exception exception)
    {
        var dialog = new FAContentDialog
        {
            Title = CrashDialogText.Title,
            Content = CrashText(CrashDialogText.FormatMessage(exception.Message)),
            PrimaryButtonText = CrashReportService.IsConfigured ? CrashDialogText.Send : "",
            CloseButtonText = CrashDialogText.Dismiss,
            DefaultButton = FAContentDialogButton.Close,
        };

        if (await dialog.ShowAsync(this) is FAContentDialogResult.Primary)
            await SendCrashReportAsync(exception);
    }

    private async Task SendCrashReportAsync(Exception exception)
    {
        var status = new TextBlock { Text = CrashDialogText.Sending, TextWrapping = TextWrapping.Wrap };
        var progress = new ProgressBar { IsIndeterminate = true, Margin = new(0, 12, 0, 0) };
        var dialog = new FAContentDialog
        {
            Title = CrashDialogText.SendingTitle,
            Content = new StackPanel { MaxWidth = 400, Children = { status, progress } },
        };

        // No button until the send ends, as the Windows app's progress dialog
        var shown = dialog.ShowAsync(this);
        var result = await CrashReportService.SendAsync(exception);

        var message = result.Success ? CrashDialogText.SentMessage : CrashDialogText.SendFailedMessage;
#if DEBUG
        if (!result.Success && !string.IsNullOrWhiteSpace(result.Error))
            message += $"\n\n{result.Error}";
#endif

        // FluentAvalonia lays out the buttons only when a dialog opens, so the outcome gets its own dialog
        dialog.Hide();
        await shown;

        var outcome = new FAContentDialog
        {
            Title = CrashDialogText.Title,
            Content = CrashText(message),
            CloseButtonText = CrashDialogText.Dismiss,
            DefaultButton = FAContentDialogButton.Close,
        };

        await outcome.ShowAsync(this);
    }

    /// <summary>The message, selectable for copying, scrolling when the exception is long.</summary>
    private static Control CrashText(string message) => new ScrollViewer
    {
        MaxHeight = 420,
        MaxWidth = 520,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        Content = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Stretch },
    };
}
