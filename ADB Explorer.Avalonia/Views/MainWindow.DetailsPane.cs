using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using Avalonia.Controls;
using Avalonia.Input;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow
{
    private const double DetailsPaneMinWidth = 200;

    /// <summary>The pane's column takes the saved width while open; dragging its edge saves the new one.</summary>
    private void InitializeDetailsPane()
    {
        CoreData.Settings.PropertyChanged += OnDetailsPaneSettingChanged;
        DetailsPaneSplitter.DragCompleted += (_, _) => SaveDetailsPaneWidth();
        ApplyDetailsPaneWidth();
    }

    private void OnDetailsPaneSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettingsBase.IsDetailsPaneOpen))
            ApplyDetailsPaneWidth();
    }

    /// <summary>Slides the pane open or shut from its edge, while animations are on.</summary>
    private void ApplyDetailsPaneWidth()
    {
        var column = ContentArea.ColumnDefinitions[2];
        var open = CoreData.Settings.IsDetailsPaneOpen;
        var width = open ? Math.Max(DetailsPaneMinWidth, CoreData.Settings.DetailsPaneWidth) : 0;

        // The minimum holds it open by dragging; while it slides, it would stop the slide short
        column.MinWidth = 0;
        if (open)
            DetailsPaneHost.IsVisible = true;

        Motion.Tween(column, column.ActualWidth, width, w => column.Width = new GridLength(w), () =>
        {
            column.MinWidth = open ? DetailsPaneMinWidth : 0;
            DetailsPaneHost.IsVisible = open;
        });
    }

    private void SaveDetailsPaneWidth()
    {
        var width = ContentArea.ColumnDefinitions[2].ActualWidth;

        if (CoreData.Settings.IsDetailsPaneOpen && width >= DetailsPaneMinWidth)
            CoreData.Settings.DetailsPaneWidth = (int)width;
    }
}
