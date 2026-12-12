using static ADB_Explorer.Services.DialogService;

namespace ADB_Explorer.Controls;

/// <summary>
/// Interaction logic for AdbContentDialog.xaml
/// </summary>
[ObservableObject]
public partial class AdbContentDialog : UserControl
{
    [ObservableProperty]
    public partial string MessageToCopy { get; set; } = "";

    [ObservableProperty]
    public partial string CheckBoxContent { get; set; } = "";

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = false;

    public BaseAction CopyCommand => new(() => true, () =>
    {
        // OpenClipboard can transiently fail with CLIPBRD_E_CANT_OPEN when another
        // process (clipboard manager, RDP bridge, AV scanner) briefly holds the
        // clipboard open. Retry a few times before giving up.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetText(MessageToCopy);
                break;
            }
            catch (COMException) when (attempt < 2)
            {
                Thread.Sleep(50);
            }
        }

        MessageToCopy = "";
    });

    private static AppIcon? GetIcon(DialogIcon icon) => icon switch
    {
        DialogIcon.None => null,
        DialogIcon.Critical => AppIcon.DismissCircle,
        DialogIcon.Exclamation => AppIcon.ErrorCircle,
        DialogIcon.Informational => AppIcon.Info,
        DialogIcon.Tip => AppIcon.Lightbulb,
        DialogIcon.Delete => AppIcon.Delete,
        _ => throw new NotImplementedException(),
    };

    public AdbContentDialog()
    {
        InitializeComponent();
    }

    public static AdbContentDialog StringDialog(string content, DialogIcon icon = DialogIcon.None, bool censorContent = true, bool copyToClipboard = false, string checkBoxContent = "")
    {
        var dialog = new AdbContentDialog();

        if (censorContent)
        {
            content = content.Replace(AdbExplorerConst.RECYCLE_PATH, Strings.Resources.S_DRIVE_TRASH);
        }

        if (copyToClipboard)
            dialog.MessageToCopy = content;

        dialog.Icon.Icon = GetIcon(icon);
        dialog.ContentPresenter.Visibility = Visibility.Collapsed;
        dialog.DialogContent.Visibility = Visibility.Visible;
        dialog.DialogContent.Text = content;
        dialog.CheckBoxContent = checkBoxContent;

        return dialog;
    }

    public static AdbContentDialog CustomContentDialog(UIElement content, DialogIcon icon = DialogIcon.None)
    {
        var dialog = new AdbContentDialog();

        dialog.SetDialogIcon(icon);
        dialog.ContentPresenter.Visibility = Visibility.Visible;
        dialog.DialogContent.Visibility = Visibility.Collapsed;
        dialog.ContentPresenter.Content = content;
        dialog.CheckBoxContent = "";

        return dialog;
    }

    public void SetDialogIcon(DialogIcon icon) => Icon.Icon = GetIcon(icon);
}
