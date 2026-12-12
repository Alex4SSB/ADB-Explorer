using ADB_Explorer.Models;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// The marks of a tab drag, as the Windows app's MainWindow.TabDrop: the half of a pane a dropped tab splits it on,
/// sliding between zones, and the pill on the tab strip where a dropped tab or new tab goes.
/// </summary>
internal static class TabDropHints
{
    private const double HintInset = 6;

    private static readonly TimeSpan HintSlide = TimeSpan.FromMilliseconds(180);

    private static Border? _hint;
    private static SplitSide? _hintedSide;
    private static Rectangle? _pill;

    /// <summary>Shows the hint over the half of <paramref name="region"/> that <paramref name="side"/> names.</summary>
    public static void ShowSplit(Control region, SplitSide side)
    {
        if (AdornerLayer.GetAdornerLayer(region) is not { } layer)
            return;

        var hint = _hint ??= CreateHint();
        if (hint.Parent != layer)
        {
            (hint.Parent as AdornerLayer)?.Children.Remove(hint);
            layer.Children.Add(hint);
        }

        var appearing = !hint.IsVisible || !ReferenceEquals(AdornerLayer.GetAdornedElement(hint), region);
        AdornerLayer.SetAdornedElement(hint, region);
        if (_hintedSide == side && !appearing)
            return;

        _hintedSide = side;
        var width = region.Bounds.Width / 2;
        var height = region.Bounds.Height / 2;
        var margin = side switch
        {
            SplitSide.Left => new Thickness(0, 0, width, 0),
            SplitSide.Right => new Thickness(width, 0, 0, 0),
            SplitSide.Top => new Thickness(0, 0, 0, height),
            _ => new Thickness(0, height, 0, 0),
        };

        // Appearing, it is placed straight away; already shown, it eases from where it was
        hint.Transitions = appearing || !Motion.Enabled ? null : [new ThicknessTransition { Property = Layoutable.MarginProperty, Duration = HintSlide, Easing = new CubicEaseOut() }];
        hint.Margin = margin + new Thickness(HintInset);
        hint.IsVisible = true;
    }

    public static void HideSplit()
    {
        _hintedSide = null;
        if (_hint is not null)
            _hint.IsVisible = false;
    }

    /// <summary>Shows the pill at <paramref name="x"/> on <paramref name="strip"/>, centered on a tab body from <paramref name="top"/> as tall as <paramref name="height"/>.</summary>
    public static void ShowPill(Control strip, double x, double top, double height)
    {
        if (AdornerLayer.GetAdornerLayer(strip) is not { } layer)
            return;

        var pill = _pill ??= CreatePill();
        if (pill.Parent != layer)
        {
            (pill.Parent as AdornerLayer)?.Children.Remove(pill);
            layer.Children.Add(pill);
        }

        AdornerLayer.SetAdornedElement(pill, strip);
        var left = Math.Clamp(x - pill.Width / 2, 0, Math.Max(0, strip.Bounds.Width - pill.Width));
        pill.Margin = new Thickness(left, top + (height - pill.Height) / 2, 0, 0);
        pill.IsVisible = true;
    }

    public static void HidePill()
    {
        if (_pill is not null)
            _pill.IsVisible = false;
    }

    /// <summary>What shows, for the debug pipe.</summary>
    public static string State
    {
        get
        {
            var side = _hint?.IsVisible == true ? _hintedSide?.ToString() : null;

            return $"split={side ?? "none"} pill={_pill?.IsVisible == true}";
        }
    }

    public static void HideAll()
    {
        HideSplit();
        HidePill();
    }

    private static Border CreateHint()
    {
        var hint = new Border
        {
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            Opacity = 0.35,
            IsHitTestVisible = false,
            IsVisible = false,
        };
        hint[!Border.BackgroundProperty] = hint.GetResourceObservable("AccentFillColorDefaultBrush").ToBinding();
        hint[!Border.BorderBrushProperty] = hint.GetResourceObservable("AccentFillColorDefaultBrush").ToBinding();

        return hint;
    }

    private static Rectangle CreatePill()
    {
        var pill = new Rectangle
        {
            Width = 3,
            Height = 18,
            RadiusX = 2,
            RadiusY = 2,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            IsVisible = false,
        };
        pill[!Shape.FillProperty] = pill.GetResourceObservable("AccentFillColorDefaultBrush").ToBinding();

        return pill;
    }
}
