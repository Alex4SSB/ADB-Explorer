using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Moves a selection pill on a Canvas as WinUI 3's NavigationView (PlayIndicatorAnimations): its leading edge
/// stretches to the new row in a third of the time, then its trailing edge catches up. Still when animations are off.
/// </summary>
internal sealed class PillFlight(Rectangle pill, double height)
{
    private static readonly TimeSpan Stretch = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Shrink = TimeSpan.FromMilliseconds(400);

    // WinUI's c_frame1 and c_frame2 cubic beziers
    private static readonly Easing StretchEase = new SplineEasing(0.9, 0.1, 1.0, 0.2);
    private static readonly Easing ShrinkEase = new SplineEasing(0.1, 0.9, 0.2, 1.0);

    private double? _flyingTo;

    public double Height => height;

    public void MoveTo(double top, bool animate)
    {
        // Layout passes during a flight to the same row leave it running
        if (_flyingTo == top)
            return;

        var from = Canvas.GetTop(pill);
        Motion.Stop(pill);
        _flyingTo = null;

        if (!animate || !Motion.Enabled || double.IsNaN(from) || from == top)
        {
            Canvas.SetTop(pill, top);
            pill.Height = height;
            return;
        }

        _flyingTo = top;
        var span = Math.Abs(top - from) + height;
        pill.Height = height;

        if (top > from)
        {
            // Down: the bottom edge leads, then the top follows
            Motion.Tween(pill, height, span, h => pill.Height = h, duration: Stretch, ease: StretchEase, done: () =>
                Motion.Tween(pill, from, top, t =>
                {
                    Canvas.SetTop(pill, t);
                    pill.Height = top + height - t;
                }, Done, Shrink, ShrinkEase));
        }
        else
        {
            // Up: the top edge leads, then the bottom follows
            Motion.Tween(pill, from, top, t =>
            {
                Canvas.SetTop(pill, t);
                pill.Height = from + height - t;
            }, duration: Stretch, ease: StretchEase, done: () =>
                Motion.Tween(pill, span, height, h => pill.Height = h, Done, Shrink, ShrinkEase));
        }
    }

    private void Done()
    {
        _flyingTo = null;
        pill.Height = height;
    }
}
