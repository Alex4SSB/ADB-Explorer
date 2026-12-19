using ADB_Explorer.Models.Icons;

namespace ADB_Explorer.ViewModels;

public class SettingsAction : BaseAction
{
    public enum ActionType
    {
        ChangeDefaultPath,
        ChangeAdbPath,
        ClearDefaultPath,
        ClearAdbPath,
        ResetApp,
        OpenSetupGuide,
        StartTour,
        ResetTips,
    }

    public ActionType Name { get; }

    public AppIcon Icon { get; }

    public string Tooltip { get; }

    public SettingsAction(ActionType name, Func<bool> canExecute, Action action, AppIcon icon, string tooltip)
        : base(canExecute, action)
    {
        Name = name;
        Icon = icon;
        Tooltip = tooltip;
    }
}
