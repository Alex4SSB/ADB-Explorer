using ADB_Explorer.Platform.Linux;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The Devices page's card for a snap without access to USB: the commands that allow it.</summary>
public sealed partial class SnapUsbViewModel(Func<string, Task> copyText) : ObservableObject
{
    /// <summary>The snap interfaces to connect; the card shows while there are any and no phone is on USB.</summary>
    public IReadOnlyList<string> Missing
    {
        get;
        set
        {
            if (field.SequenceEqual(value))
                return;

            field = value;
            OnPropertyChanged(nameof(WrappedCommands));
        }
    } = [];

    private string Commands => SnapInterfaces.ConnectCommands(Missing);

    /// <summary>The commands as the narrow card shows them, broken where a shell still reads one command.</summary>
    public string WrappedCommands => Commands.Replace(" connect ", " connect \\\n  ");

    [RelayCommand]
    private Task CopyAsync() => copyText(Commands);
}
