using System.ComponentModel;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public partial class MainViewModel
{
    private bool _isPaneUpdatePending;
    private bool _isPaneWired;

    public DetailsPaneViewModel DetailsPane { get; } = new();

    public bool IsDetailsPaneOpen => CoreData.Settings.IsDetailsPaneOpen;

    private ExplorerPaneViewModel? _paneWatched;

    /// <summary>Follows what the explorer shows; called once from the constructor's end.</summary>
    private void WireDetailsPane()
    {
        if (_isPaneWired)
            return;

        _isPaneWired = true;
        DetailsPane.Prompts = () => Prompts;
        DetailsPane.ThumbnailSettingsRequested += () =>
        {
            SettingsPage.ShowGroup(Strings.Resources.S_SETTINGS_GROUP_ICONS);
            ActivePage = Navigation.SpecialLocation.Settings;
        };
        CoreData.Settings.PropertyChanged += OnPaneSettingsChanged;
        PropertyChanged += OnPaneSourceChanged;
        WatchPane();
    }

    /// <summary>Follows the focused pane's location, search and drive selection.</summary>
    private void WatchPane()
    {
        if (ReferenceEquals(_paneWatched, Pane))
            return;

        if (_paneWatched is not null)
            _paneWatched.PropertyChanged -= OnPaneSourceChanged;

        _paneWatched = Pane;
        _paneWatched.PropertyChanged += OnPaneSourceChanged;
    }

    /// <summary>A pane's selection changed; the details pane follows the focused one.</summary>
    internal void OnPaneSelectionChanged(ExplorerPaneViewModel pane)
    {
        if (ReferenceEquals(pane, Pane))
            UpdateDetailsPane();
    }

    private void OnPaneSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(AppSettingsBase.IsDetailsPaneOpen))
            return;

        OnPropertyChanged(nameof(IsDetailsPaneOpen));

        // Selection isn't pushed into the pane while it's closed
        UpdateDetailsPane();
    }

    private void OnPaneSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Pane))
            WatchPane();

        DetailsPane.IsPreviewAllowed = Pane.SelectedDevice is not null && !Pane.IsDrivesView && !Pane.IsRecycleBin;

        if (e.PropertyName is nameof(ExplorerPaneViewModel.CurrentPath) or nameof(SelectedDevice) or nameof(ExplorerPaneViewModel.IsSearchMode)
            or nameof(IsExplorerPage) or nameof(ExplorerPaneViewModel.SelectedDrive) or nameof(Pane))
            UpdateDetailsPane();
    }

    /// <summary>The listed folder's own entry arrived; with nothing selected the pane describes it.</summary>
    internal void OnPaneLocationChanged(ExplorerPaneViewModel pane)
    {
        if (ReferenceEquals(pane, Pane) && pane.SelectedItems.Count == 0)
            UpdateDetailsPane();
    }

    /// <summary>Changes made together (an unselect, then a select) reach the pane once, with the final selection.</summary>
    private void UpdateDetailsPane()
    {
        if (!IsDetailsPaneOpen || _isPaneUpdatePending)
            return;

        _isPaneUpdatePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _isPaneUpdatePending = false;
            if (!IsDetailsPaneOpen || !IsExplorerPage)
                return;

            var pane = Pane;
            DetailsPane.Show(new PaneContext(
                pane.SelectedDevice,
                [.. pane.SelectedItems],
                pane.SelectedDrive,
                pane.IsDrivesView,
                pane.IsRecycleBin,
                pane.IsSearchMode,
                pane.SearchText,
                pane.CurrentPath,
                pane.ListedLocation));
        }, DispatcherPriority.Render);
    }

    [RelayCommand]
    private void ToggleDetailsPane() => CoreData.Settings.IsDetailsPaneOpen ^= true;

    /// <summary>Details or preview, as the Windows app's split toggle's mode half.</summary>
    [RelayCommand]
    private void ToggleSidePaneMode()
    {
        if (!DetailsPane.IsPreviewAllowed)
            return;

        if (CoreData.Settings.SidePane is SidePaneMode.Details)
            CoreData.Settings.SidePane = SidePaneMode.Preview;
        else
            CoreData.Settings.SidePane = SidePaneMode.Details;

        CoreData.Settings.IsDetailsPaneOpen = true;
    }
}
