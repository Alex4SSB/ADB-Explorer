using Wpf.Ui.Abstractions.Controls;

namespace ADB_Explorer.ViewModels.Pages;

public partial class SettingsViewModel : ObservableObject, INavigationAware
{
    private bool _isInitialized = false;
    private bool _themeApplyQueued;

    [ObservableProperty]
    public partial ICollectionView SettingsList { get; set; }

    [ObservableProperty]
    public partial SettingsGroup SelectedGroup { get; set; }

    [ObservableProperty]
    public partial ICollectionView GroupContent { get; set; }

    [ObservableProperty]
    public partial ICollectionView SortedSettings { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    Predicate<object> SettingsFilterPredicate => sett => ((AbstractSetting)sett).Matches(SearchText);

    public Task OnNavigatedToAsync()
    {
        if (!_isInitialized)
            InitializeViewModel();

        Data.CurrentPage.Value = typeof(Views.Pages.SettingsPage);

        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync() => Task.CompletedTask;

    /// <summary>
    /// Apply theme after the settings ComboBox finishes closing. Replacing resource
    /// dictionaries while its popup is open stalls the UI thread with no exception.
    /// </summary>
    private void QueueThemeApply()
    {
        if (_themeApplyQueued)
            return;

        _themeApplyQueued = true;
        App.SafeBeginInvoke(() =>
        {
            try
            {
                AdbThemeService.SetTheme(Data.Settings.Theme);
                AdbThemeService.SetAccent(Data.Settings.UseCustomAccent ? Data.Settings.AccentColor : null);
            }
            finally
            {
                _themeApplyQueued = false;
            }
        }, DispatcherPriority.ApplicationIdle);
    }

    private void InitializeViewModel()
    {
        Data.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.Theme) or nameof(AppSettings.UseCustomAccent))
            {
                QueueThemeApply();
            }
            else if (e.PropertyName is nameof(AppSettings.AccentColor) && Data.Settings.UseCustomAccent)
            {
                AdbThemeService.SetAccent(Data.Settings.AccentColor);
            }
        };

        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(SearchText):
                    SortedSettings.Refresh();
                    break;

                case nameof(SelectedGroup):
                    GroupContent = CollectionViewSource.GetDefaultView(SelectedGroup.Children);
                    break;

                case nameof(SortedView):
                    if (SortedView)
                        SortedSettings.Refresh();
                    else
                        GroupContent.Refresh();

                    break;

                default:
                    break;
            }
        };

        UISettings.Init();
        SettingsList = CollectionViewSource.GetDefaultView(UISettings.SettingsList);

        var navEnabled = App.Services.GetService<MainWindowViewModel>()!.IsNavigationEnabled;
        if (navEnabled)
            SelectedGroup = (SettingsGroup)UISettings.SettingsList.FirstOrDefault();
        else
            ShowWorkingDirectoriesGroup();

        SortedSettings = CollectionViewSource.GetDefaultView(UISettings.SortSettings);
        SortedSettings.Filter = SettingsFilterPredicate;

        AdbHelper.CurrentAdbState.PropertyChanged += (sender, e) =>
        {
            if (e.PropertyName == nameof(AdbHelper.CurrentAdbState.Status))
            {
                TranslateAdbStatus();
            }
        };

        TranslateAdbStatus();

        _isInitialized = true;
    }

    public void ShowWorkingDirectoriesGroup() => ShowGroup(Strings.Resources.S_SETTINGS_GROUP_WORK_DIRS);

    private void ShowGroup(string groupName)
    {
        SelectedGroup = UISettings.SettingsList.OfType<SettingsGroup>()
            .FirstOrDefault(group => group.Name == groupName);
    }

    public void EnsureWorkingDirectoriesVisible()
    {
        if (!_isInitialized)
            InitializeViewModel();
        else
            ShowWorkingDirectoriesGroup();
    }

    /// <summary>Selects <paramref name="groupName"/>, leaving the sorted list view if it's on.</summary>
    public void EnsureGroupVisible(string groupName)
    {
        if (!_isInitialized)
            InitializeViewModel();

        SortedView = false;
        ShowGroup(groupName);
    }

    private void TranslateAdbStatus()
    {
        AdbStatus = AdbHelper.CurrentAdbState.StatusMessage;
    }

    [ObservableProperty]
    public partial string? AdbStatus { get; set; }

    [ObservableProperty]
    public partial bool SortedView { get; set; }

    [RelayCommand]
    private void SortSettings()
    {
        SortedView ^= true;
    }

    [RelayCommand]
    private async Task ResetSettings()
    {
        var result = await DialogService.ShowConfirmation(
                        Strings.Resources.S_RESET_SETTINGS,
                        Strings.Resources.S_RESET_SETTINGS_TITLE,
                        primaryText: Strings.Resources.S_CONFIRM,
                        secondaryText: Strings.Resources.S_RESTART,
                        cancelText: Strings.Resources.S_CANCEL,
                        icon: DialogService.DialogIcon.Exclamation);

        if (result.Item1 == Wpf.Ui.Controls.ContentDialogResult.None)
            return;

        Data.RuntimeSettings.ResetAppSettings = true;

        if (result.Item1 == Wpf.Ui.Controls.ContentDialogResult.Secondary)
        {
            App.Services.GetService<SettingsService>()?.DeleteSettingsFile();
            CredentialVaultStore.ClearAll();
            Data.Settings?.ClearVaultSettings();

            SettingsHelper.ResetAppAction();
        }
    }
}
