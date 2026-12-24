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
        {
            ApplyView();

            // The selection stays in view in the new layout
            ScrollToSelection();
        }
        else if (e.PropertyName is nameof(ExplorerPaneViewModel.NameCheck) or nameof(ExplorerPaneViewModel.IsCheckingName))
        {
            UpdateNameChecklist();
        }
        else if (e.PropertyName is nameof(ExplorerPaneViewModel.IsBusy) or nameof(ExplorerPaneViewModel.IsDrivesView))
        {
            // As the Windows app, a listing shows the busy arrow
            Cursor = Pane is { IsBusy: true, IsDrivesView: false } ? BusyCursor : null;
        }
    }

    private void OnFileListScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.X != 0 && e.Source is ScrollViewer list)
            ColumnHeaderScroll.Offset = new(list.Offset.X, 0);
    }

    private static readonly Avalonia.Input.Cursor BusyCursor = new(Avalonia.Input.StandardCursorType.AppStarting);

    /// <summary>Content rows hide details that don't fit, as the Windows app's columns do.</summary>
    private void ApplyContentLayout(double width)
    {
        var layout = Helpers.ContentRowLayout.For(width);

        FileList.Classes.Set("noContentType", !layout.ShowsType);
        FileList.Classes.Set("noContentDateSize", !layout.ShowsDateSize);
        FileList.Classes.Set("noContentDate", !layout.ShowsDateLine);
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
        FileList.Classes.Set("detailsView", pane.IsDetailsView);

        if (!ReferenceEquals(FileList.ItemsPanel, panel))
            FileList.ItemsPanel = panel!;

        FileList.ItemTemplate = template;
    }
}
