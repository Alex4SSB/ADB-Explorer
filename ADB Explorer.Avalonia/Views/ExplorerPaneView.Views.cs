using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.ViewModels;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>Swaps the file list between Details rows, Content rows and wrapping icon cells as the view size changes.</summary>
public partial class ExplorerPaneView
{
    private IDataTemplate? _detailsTemplate;

    private ITemplate<Panel?>? _detailsPanel;

    private void OnPanePropertyChangedForViews(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerPaneViewModel.ThumbsSize))
            ApplyView();
    }

    private void ApplyView()
    {
        if (Pane is not { } pane)
            return;

        _detailsTemplate ??= FileList.ItemTemplate;
        _detailsPanel ??= FileList.ItemsPanel;
        IDataTemplate? template = _detailsTemplate;
        var panel = _detailsPanel;

        if (pane.IsContentView)
            template = (IDataTemplate)FileList.Resources["ContentItemTemplate"]!;

        if (pane.IsIconView)
        {
            template = (IDataTemplate)FileList.Resources["IconItemTemplate"]!;
            panel = (ITemplate<Panel?>)FileList.Resources["IconItemsPanel"]!;
        }

        FileList.Classes.Set("iconView", pane.IsIconView);

        if (!ReferenceEquals(FileList.ItemsPanel, panel))
            FileList.ItemsPanel = panel!;

        FileList.ItemTemplate = template;
    }
}
