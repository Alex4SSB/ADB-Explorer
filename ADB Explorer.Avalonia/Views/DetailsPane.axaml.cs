using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.ViewModels;
using Avalonia.Controls;
using AvaloniaEdit.Highlighting;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The details and preview pane. The editor's text isn't bindable, so this keeps it in step with the
/// view-model: a load replaces it, an edit marks it unsaved, and a save makes the edited text the saved one.
/// </summary>
public partial class DetailsPane : UserControl
{
    private DetailsPaneViewModel? _viewModel;

    /// <summary>The text as loaded or last saved; an edit that returns to it isn't unsaved.</summary>
    private string _savedText = "";

    public DetailsPane()
    {
        InitializeComponent();

        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.TextChanged += (_, _) => OnEditorTextChanged();
        DataContextChanged += (_, _) => Attach(DataContext as DetailsPaneViewModel);
    }

    private void Attach(DetailsPaneViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.GetEditorText = null;
            _viewModel.SavedText = null;
        }

        _viewModel = viewModel;
        if (viewModel is null)
            return;

        viewModel.PropertyChanged += OnViewModelChanged;
        viewModel.GetEditorText = () => Editor.Text;
        viewModel.SavedText = text => _savedText = text;
        LoadEditorText();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DetailsPaneViewModel.EditorText))
            LoadEditorText();
        else if (e.PropertyName is nameof(DetailsPaneViewModel.SelectedSyntax) or nameof(DetailsPaneViewModel.PreviewExtension))
            ApplyHighlighting();
    }

    private void LoadEditorText()
    {
        if (_viewModel is null)
            return;

        _savedText = _viewModel.EditorText ?? "";
        Editor.Text = _savedText;
        Editor.ScrollToHome();
        ApplyHighlighting();
    }

    private void OnEditorTextChanged()
    {
        if (_viewModel is { EditorText: not null } viewModel)
            viewModel.HasUnsavedChanges = Editor.Text != _savedText;
    }

    /// <summary>The chosen definition, or by the file's extension on automatic, as the Windows app picks it.</summary>
    private void ApplyHighlighting()
    {
        if (_viewModel is not { } viewModel || viewModel.SelectedSyntax is { IsHex: true } or { IsPlain: true })
        {
            Editor.SyntaxHighlighting = null;
            return;
        }

        if (viewModel.SelectedSyntax.HighlightingName is { } name)
            Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition(name);
        else if (!string.IsNullOrEmpty(viewModel.PreviewExtension))
            Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(viewModel.PreviewExtension);
        else
            Editor.SyntaxHighlighting = null;
    }
}
