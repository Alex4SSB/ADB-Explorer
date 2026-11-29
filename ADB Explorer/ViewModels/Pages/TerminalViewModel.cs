using Wpf.Ui.Abstractions.Controls;

namespace ADB_Explorer.ViewModels.Pages;

/// <summary>The Windows app's Terminal page: <see cref="TerminalViewModelBase"/> with the page's navigation.</summary>
public partial class TerminalViewModel : TerminalViewModelBase, INavigationAware
{
    public TerminalViewModel()
    {
        Data.DevicesObjectCreated += (_, _) => App.SafeInvoke(AttachToDevicesObject);
    }

    public Task OnNavigatedToAsync()
    {
        AttachToDevicesObject();
        SelectDefault();

        Data.CurrentPage.Value = typeof(Views.Pages.TerminalPage);

        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync() => Task.CompletedTask;

    private void AttachToDevicesObject()
    {
        if (Data.DevicesObject?.UIList is not null)
            AttachToDevices(Data.DevicesObject);
    }
}
