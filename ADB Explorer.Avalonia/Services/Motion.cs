using System.Runtime.CompilerServices;
using ADB_Explorer.Models;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// The app's animations, all behind one setting: style transitions apply under the window's <c>motion</c> class,
/// and sizes that styles can't animate (grid columns, auto sizes) are tweened here.
/// </summary>
internal static class Motion
{
    public const string WindowClass = "motion";

    public static readonly TimeSpan Normal = TimeSpan.FromMilliseconds(250);

    private static readonly Easing Ease = new CubicEaseOut();

    private static readonly ConditionalWeakTable<object, DispatcherTimer> Running = [];

    public static bool Enabled => !CoreData.Settings.DisableAnimation;

    /// <summary>Moves a value from one end to the other, each frame through <paramref name="set"/>; a newer tween of the same key replaces it.</summary>
    public static void Tween(object key, double from, double to, Action<double> set, Action? done = null, TimeSpan? duration = null, Easing? ease = null)
    {
        Stop(key);

        var length = duration ?? Normal;
        if (!Enabled || from == to || double.IsNaN(from) || double.IsNaN(to))
        {
            set(to);
            done?.Invoke();
            return;
        }

        var start = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            var progress = Math.Min(1, (DateTime.UtcNow - start) / length);
            set(from + ((to - from) * (ease ?? Ease).Ease(progress)));
            if (progress < 1)
                return;

            Stop(key);
            done?.Invoke();
        };

        Running.AddOrUpdate(key, timer);
        set(from);
        timer.Start();
    }

    public static void Stop(object key)
    {
        if (!Running.TryGetValue(key, out var timer))
            return;

        timer.Stop();
        Running.Remove(key);
    }

    /// <summary>
    /// Runs <paramref name="change"/>, then grows or shrinks <paramref name="control"/> from its old height
    /// to its new natural one, and leaves the height automatic again.
    /// </summary>
    public static void AnimateHeight(Control control, Action change)
    {
        var from = control.Bounds.Height;
        Stop(control);
        change();

        if (!Enabled || !control.IsEffectivelyVisible)
        {
            control.Height = double.NaN;
            return;
        }

        // A layout pass, not a Measure call: items shown or hidden by the change only invalidate their
        // ancestors' measure during layout, so measuring here would return the old height
        control.Height = double.NaN;
        TopLevel.GetTopLevel(control)?.UpdateLayout();
        var to = control.Bounds.Height;
        control.Height = from;

        control.ClipToBounds = true;
        Tween(control, from, to, h => control.Height = h, () => control.Height = double.NaN);
    }

    /// <summary>Opens or closes an element by its width, hiding it once closed.</summary>
    public static void AnimateWidth(Layoutable control, double openWidth, bool open)
    {
        var from = control.IsVisible ? control.Bounds.Width : 0;
        if (open)
            control.IsVisible = true;

        Tween(control, from, open ? openWidth : 0, w => control.Width = w, () =>
        {
            control.Width = openWidth;
            control.IsVisible = open;
        });
    }
}
