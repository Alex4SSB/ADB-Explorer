using System.Windows.Input;
using ADB_Explorer.AvaloniaUI.Services;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>How an action's icon moves when the action runs, as the Windows app's StyleHelper.ContentAnimation.</summary>
public enum ContentAnimation
{
    None,
    Bounce,
    RotateCW,
    RotateCCW,
    LeftMarquee,
    RightMarquee,
    UpMarquee,
    DownMarquee,
    Pulsate,
}

/// <summary>
/// Plays a toolbar button's <see cref="ContentAnimation"/> on its icon when its action runs: on a click, or when
/// its command runs from a shortcut or a mouse button (<see cref="NotifyRan"/>). The timings are the Windows app's (AdbMenuItem).
/// </summary>
public static class ActionAnimation
{
    public static readonly AttachedProperty<ContentAnimation> KindProperty =
        AvaloniaProperty.RegisterAttached<Button, ContentAnimation>("Kind", typeof(ActionAnimation));

    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Medium = TimeSpan.FromMilliseconds(200);
    private const double MarqueeDistance = 30;

    private static event Action<ICommand>? Ran;

    static ActionAnimation()
    {
        KindProperty.Changed.AddClassHandler<Button>((button, e) =>
        {
            if (e.OldValue is ContentAnimation.None && e.NewValue is not ContentAnimation.None)
                Watch(button);
        });
    }

    public static ContentAnimation GetKind(Button button) => button.GetValue(KindProperty);

    public static void SetKind(Button button, ContentAnimation value) => button.SetValue(KindProperty, value);

    /// <summary>A command ran without its button's click, from a key or a mouse button: its button's icon moves too.</summary>
    public static void NotifyRan(ICommand command) => Ran?.Invoke(command);

    private static void Watch(Button button)
    {
        button.Click += (_, _) => Play(button);

        void OnRan(ICommand command)
        {
            if (ReferenceEquals(command, button.Command))
                Play(button);
        }

        button.AttachedToVisualTree += (_, _) => Ran += OnRan;
        button.DetachedFromVisualTree += (_, _) => Ran -= OnRan;
        if (button.IsAttachedToVisualTree())
            Ran += OnRan;
    }

    private static void Play(Button button)
    {
        if (!Motion.Enabled || button.Content is not Control icon)
            return;

        icon.RenderTransformOrigin = RelativePoint.Center;
        switch (GetKind(button))
        {
            case ContentAnimation.Bounce:
                Bounce(icon);
                break;
            case ContentAnimation.RotateCW:
                Rotate(icon, 1);
                break;
            case ContentAnimation.RotateCCW:
                Rotate(icon, -1);
                break;
            case ContentAnimation.LeftMarquee:
                Marquee(icon, -1, 0);
                break;
            case ContentAnimation.RightMarquee:
                Marquee(icon, 1, 0);
                break;
            case ContentAnimation.UpMarquee:
                Marquee(icon, 0, -1);
                break;
            case ContentAnimation.DownMarquee:
                Marquee(icon, 0, 1);
                break;
            case ContentAnimation.Pulsate:
                Pulsate(icon, 3);
                break;
        }
    }

    // Up 4 and back, landing with a bounce
    private static void Bounce(Control icon)
    {
        var move = new TranslateTransform();
        icon.RenderTransform = move;
        Motion.Tween(icon, 0, -4, y => move.Y = y, duration: Short, done: () =>
            Motion.Tween(icon, -4, 0, y => move.Y = y, () => icon.RenderTransform = null, Short, new BounceEaseOut()));
    }

    private static void Rotate(Control icon, int direction)
    {
        var turn = new RotateTransform();
        icon.RenderTransform = turn;
        Motion.Tween(icon, 0, 360 * direction, a => turn.Angle = a, () => icon.RenderTransform = null, Medium, new LinearEasing());
    }

    // Out of one side, back in from the other
    private static void Marquee(Control icon, int dx, int dy)
    {
        var move = new TranslateTransform();
        icon.RenderTransform = move;

        void Set(double d)
        {
            move.X = dx * d;
            move.Y = dy * d;
        }

        Motion.Tween(icon, 0, MarqueeDistance, Set, duration: Short, ease: new LinearEasing(), done: () =>
            Motion.Tween(icon, -MarqueeDistance, 0, Set, () => icon.RenderTransform = null, Short, new BounceEaseOut()));
    }

    private static void Pulsate(Control icon, int times)
    {
        if (times == 0)
            return;

        Motion.Tween(icon, 1, 0.4, o => icon.Opacity = o, duration: TimeSpan.FromMilliseconds(150), done: () =>
            Motion.Tween(icon, 0.4, 1, o => icon.Opacity = o, () => Pulsate(icon, times - 1), TimeSpan.FromMilliseconds(150)));
    }
}
