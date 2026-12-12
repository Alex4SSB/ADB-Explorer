using System.Linq.Expressions;

namespace ADB_Explorer.ViewModels;

/// <summary>A color picked in a dialog; WPF-only, since the color type and picker are.</summary>
public class ColorSetting : ValueSetting
{
    public Color PickerColor
    {
        get => (Color)(valueProp!.GetValue(Settings) ?? default(Color));
        set => valueProp!.SetValue(Settings, value);
    }

    public AsyncRelayCommand PickColorCommand { get; }

    protected override string ValuePropertyName => nameof(PickerColor);

    public ColorSetting(Expression<Func<Color>> propertyExpr,
                        string description,
                        PropertyInfo? visibleProp = null,
                        object? icon = null)
        : base(ExtractPropertyInfo(propertyExpr), description, visibleProp, icon)
    {
        PickColorCommand = new AsyncRelayCommand(async () =>
        {
            var panel = new ColorPickerPanel
            {
                SelectedColor = PickerColor
            };

            var result = await DialogService.ShowDialog(
                AdbContentDialog.CustomContentDialog(panel),
                Strings.Resources.S_PICK_COLOR,
                primaryText: Strings.Resources.S_CONFIRM,
                closeText: Strings.Resources.S_CANCEL);

            if (result == Wpf.Ui.Controls.ContentDialogResult.Primary)
                PickerColor = panel.SelectedColor;
        });
    }
}
