using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using static ADB_Explorer.Services.FileOperationBase;
using Ic = ADB_Explorer.Models.Icons.AppIcon;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>Each operation type's icon, as the Windows app's FileOperation.OpIcon picks it, 16 px.</summary>
public static class OperationIcons
{
    private const double Size = 16;

    public static readonly FuncValueConverter<OperationType, Control> Converter = new(For);

    public static Control For(OperationType type) => type switch
    {
        OperationType.Pull => Transfer(pull: true),
        OperationType.Push => Transfer(pull: false),
        OperationType.Recycle => Recycle(),
        OperationType.Move => Glyph(Ic.FolderMove),
        OperationType.Delete => Composed(ComposedIcons.Delete),
        OperationType.Copy => Composed(ComposedIcons.Copy),
        OperationType.Restore => Composed(ComposedIcons.Restore),
        // The Update modified action's icon
        OperationType.Update => Glyph(Ic.Calendar),
        OperationType.Install => Composed(ComposedIcons.Install),
        OperationType.Rename => Composed(ComposedIcons.RenameA),
        OperationType.Compress => Composed(ComposedIcons.Zip),
        OperationType.Extract => Composed(ComposedIcons.FolderArrowRight),
        _ => new Panel(),
    };

    private static AppIconView Glyph(Ic icon, double size = Size) => new() { Icon = icon, Size = size };

    private static ComposedIconView Composed(ComposedIcon icon) => new() { Icon = icon, Size = Size };

    /// <summary>PullIcon and PushIcon: a phone and an accent arrow out of or into it, scaled to the icon's box.</summary>
    private static Control Transfer(bool pull)
    {
        var arrow = Glyph(pull ? Ic.ChevronRight : Ic.ChevronLeft, 14);
        arrow.Classes.Add("accentGlyph");

        // The Windows app's negative margin crops the glyphs' side bearings, so the Viewbox scales them up
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = -5, Margin = new(-5, 0) };
        panel.Children.Add(Glyph(Ic.Phone, 18));
        panel.Children.Add(arrow);

        return new Viewbox { Width = Size, Height = Size, Stretch = Stretch.Uniform, Child = panel };
    }

    /// <summary>RecycleIcon: a bin with an accent sync arrow at its lower right.</summary>
    private static Control Recycle()
    {
        var sync = Glyph(Ic.SyncSmall, 20);
        sync.Classes.Add("accentGlyph");
        sync.Margin = new(0, 0, -26, -15);

        var grid = new Grid { Width = Size, Height = Size, ClipToBounds = false };
        grid.Children.Add(Glyph(Ic.Delete));
        grid.Children.Add(sync);

        return grid;
    }
}
