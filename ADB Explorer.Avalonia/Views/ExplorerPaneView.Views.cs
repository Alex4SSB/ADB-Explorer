using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.ViewModels;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>Swaps the file list between Details rows, Content rows and wrapping icon cells as the view size changes.</summary>
public partial class MainWindow
{
    private MainViewModel? _viewsViewModel;

    private IDataTemplate? _detailsTemplate;

    private ITemplate<Panel?>? _detailsPanel;

    private void AttachViews(MainViewModel? viewModel)
    {
        if (_viewsViewModel is not null)
            _viewsViewModel.PropertyChanged -= OnViewsViewModelChanged;

        _viewsViewModel = viewModel;
        _detailsTemplate ??= FileList.ItemTemplate;
        _detailsPanel ??= FileList.ItemsPanel;

        if (viewModel is null)
            return;

        viewModel.PropertyChanged += OnViewsViewModelChanged;
        ApplyView(viewModel);
    }

    private void OnViewsViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ThumbsSize) && sender is MainViewModel viewModel)
            ApplyView(viewModel);
    }

    private void ApplyView(MainViewModel viewModel)
    {
        IDataTemplate? template = _detailsTemplate;
        var panel = _detailsPanel;

        if (viewModel.IsContentView)
            template = (IDataTemplate)FileList.Resources["ContentItemTemplate"]!;

        if (viewModel.IsIconView)
        {
            template = (IDataTemplate)FileList.Resources["IconItemTemplate"]!;
            panel = (ITemplate<Panel?>)FileList.Resources["IconItemsPanel"]!;
        }

        FileList.Classes.Set("iconView", viewModel.IsIconView);

        if (!ReferenceEquals(FileList.ItemsPanel, panel))
            FileList.ItemsPanel = panel!;

        FileList.ItemTemplate = template;
    }
}
