using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// A drag that stays inside the window, run on pointer capture instead of the platform's drag: under XWayland that one
/// grabs the pointer and swallows Escape and the right button, which cancel a drag here as in the Windows app.
/// Drop targets get the usual DragEnter, DragOver, DragLeave and Drop events.
/// </summary>
internal sealed class InAppDrag
{
    private readonly TopLevel _topLevel;
    private readonly Control _source;
    private readonly IPointer _pointer;
    private readonly IDataTransfer _data;
    private readonly DragDropEffects _allowed;
    private readonly TaskCompletionSource<DragDropEffects> _result = new();

    private Interactive? _target;
    private DragDropEffects _effect = DragDropEffects.None;
    private KeyModifiers _modifiers;

    private readonly XdsDragSource? _external;

    private InAppDrag(TopLevel topLevel, Control source, IPointer pointer, IDataTransfer data, DragDropEffects allowed, XdsDragSource? external)
    {
        _external = external;
        _topLevel = topLevel;
        _source = source;
        _pointer = pointer;
        _data = data;
        _allowed = allowed;
    }

    /// <summary>Where the last drag ended, for the debug pipe.</summary>
    public static string LastTrace { get; private set; } = "";

    /// <summary>The drag currently running, if any.</summary>
    public static InAppDrag? Current { get; private set; }

    /// <summary>Runs a drag of <paramref name="data"/> from the press that started it; returns the effect of the drop, None if cancelled.</summary>
    /// <remarks>With <paramref name="external"/>, the drag goes on outside the window as an X11 drag offering XDS.</remarks>
    public static Task<DragDropEffects> RunAsync(Control source, PointerEventArgs press, IDataTransfer data, DragDropEffects allowed, XdsDragSource? external = null)
    {
        if (TopLevel.GetTopLevel(source) is not { } topLevel)
        {
            external?.Dispose();
            return Task.FromResult(DragDropEffects.None);
        }

        Current?.Finish(DragDropEffects.None);

        var drag = new InAppDrag(topLevel, source, press.Pointer, data, allowed, external);
        Current = drag;
        drag.Start(press);

        return drag._result.Task;
    }

    private void Start(PointerEventArgs press)
    {
        _pointer.Capture(_source);
        _topLevel.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _topLevel.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        _topLevel.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _topLevel.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        _topLevel.AddHandler(InputElement.KeyUpEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        _topLevel.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);

        Update(press.GetPosition(_topLevel), press.KeyModifiers);
    }

    // A button pressed while the left one is held comes as a move, not a press
    private void OnMoved(object? sender, PointerEventArgs e)
    {
        e.Handled = true;
        if (e.GetCurrentPoint(_topLevel).Properties.PointerUpdateKind is PointerUpdateKind.RightButtonPressed
            or PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed)
        {
            Cancel();
            return;
        }

        Update(e.GetPosition(_topLevel), e.KeyModifiers);

        // A release this drag never saw (it went elsewhere) still drops, rather than leaving the drag running
        if (!e.GetCurrentPoint(_topLevel).Properties.IsLeftButtonPressed)
            Drop(e.GetPosition(_topLevel));
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Handled = true;
        if (e.InitialPressMouseButton is MouseButton.Left)
            Drop(e.GetPosition(_topLevel));
    }

    private bool IsOutside(Point point) => _external is not null && !new Rect(_topLevel.ClientSize).Contains(point);

    private void Drop(Point point)
    {
        if (IsOutside(point))
        {
            if (_external is { Accepting: true })
            {
                _ = _external.DropAsync();
                Finish(DragDropEffects.Copy);
            }
            else
            {
                Cancel();
            }

            return;
        }

        if (_target is null || _effect is DragDropEffects.None)
        {
            Cancel();
            return;
        }

        var drop = Raise(DragDrop.DropEvent, _target, point);
        Finish(drop & _allowed);
    }

    // Any other button cancels the drag, and goes no further: no menu opens under the pointer
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
        Cancel();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key is Key.Escape)
        {
            Cancel();
            return;
        }

        // Ctrl turns a move into a copy as soon as it's pressed, not on the next move.
        // The key's own press comes before its flag is set, so the flag is worked out from the key.
        var modifiers = WithKey(e.KeyModifiers, e.Key, e.RoutedEvent == InputElement.KeyDownEvent);
        if (_target is not null && modifiers != _modifiers)
        {
            _modifiers = modifiers;
            _effect = Raise(DragDrop.DragOverEvent, _target, _lastPoint);
            UpdateCursor();
        }
    }

    private static KeyModifiers WithKey(KeyModifiers modifiers, Key key, bool down)
    {
        var flag = key switch
        {
            Key.LeftCtrl or Key.RightCtrl => KeyModifiers.Control,
            Key.LeftShift or Key.RightShift => KeyModifiers.Shift,
            Key.LeftAlt or Key.RightAlt => KeyModifiers.Alt,
            _ => KeyModifiers.None,
        };

        return down ? modifiers | flag : modifiers & ~flag;
    }

    /// <summary>
    /// Set by a target for the plain arrow, as the Windows app's: over the dragged items' own folder,
    /// or over the tab strip. Cleared before each event.
    /// </summary>
    public static bool PlainCursor { get; set; }

    private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(Current, this))
            Cancel();
    }

    private Point _lastPoint;

    private void Update(Point point, KeyModifiers modifiers)
    {
        _lastPoint = point;
        _modifiers = modifiers;
        var outside = IsOutside(point);
        if (_external is not null)
            _external.Active = outside;

        // Outside the window the X11 source finds the target; the effect follows what it answered
        var target = outside ? null : TargetAt(point);

        if (!ReferenceEquals(target, _target))
        {
            if (_target is not null)
                Raise(DragDrop.DragLeaveEvent, _target, point);

            _target = target;
            _effect = target is null ? DragDropEffects.None : Raise(DragDrop.DragEnterEvent, target, point);
        }
        else if (target is not null)
        {
            _effect = Raise(DragDrop.DragOverEvent, target, point);
        }

        // The window gets the event too, wherever the pointer is, so its drag image follows
        if (target is null)
            Raise(DragDrop.DragOverEvent, _topLevel, point);

        if (outside && _external is { Accepting: true })
            _effect = DragDropEffects.Copy;

        UpdateCursor();
    }

    /// <summary>The element under the pointer that takes drops, or its nearest ancestor that does.</summary>
    private Interactive? TargetAt(Point point)
    {
        for (var visual = _topLevel.InputHitTest(point) as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Interactive interactive && DragDrop.GetAllowDrop(interactive) && !ReferenceEquals(visual, _topLevel))
                return interactive;
        }

        return null;
    }

    private DragDropEffects Raise(RoutedEvent<DragEventArgs> routedEvent, Interactive target, Point point)
    {
        // The event's point is the target's own: GetPosition translates from there
        var local = target is Visual visual ? _topLevel.TranslatePoint(point, visual) ?? point : point;
        var args = new DragEventArgs(routedEvent, _data, target, local, _modifiers) { DragEffects = _allowed };
        if (routedEvent != DragDrop.DragLeaveEvent)
            PlainCursor = false;

        target.RaiseEvent(args);

        return args.DragEffects & _allowed;
    }

    private void UpdateCursor()
    {
        // The theme's dnd cursors, which Avalonia's X11 backend loads for these
        StandardCursorType type;
        if (PlainCursor && _target is not null)
            type = StandardCursorType.Arrow;
        else if (_effect.HasFlag(DragDropEffects.Move))
            type = StandardCursorType.DragMove;
        else if (_effect.HasFlag(DragDropEffects.Copy))
            type = StandardCursorType.DragCopy;
        else if (_effect.HasFlag(DragDropEffects.Link))
            type = StandardCursorType.DragLink;
        else
            type = StandardCursorType.No;

        _source.Cursor = new Cursor(type);
    }

    private void Cancel()
    {
        if (_target is not null)
            Raise(DragDrop.DragLeaveEvent, _target, _lastPoint);

        Finish(DragDropEffects.None);
    }

    private void Finish(DragDropEffects effect)
    {
        if (!ReferenceEquals(Current, this))
            return;

        Current = null;
        LastTrace = $"target={_target?.GetType().Name}/{(_target as Control)?.Name} effect={_effect} result={effect}";
        _topLevel.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
        _topLevel.RemoveHandler(InputElement.PointerReleasedEvent, OnReleased);
        _topLevel.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
        _topLevel.RemoveHandler(InputElement.KeyDownEvent, OnKey);
        _topLevel.RemoveHandler(InputElement.KeyUpEvent, OnKey);
        _topLevel.RemoveHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost);
        _source.Cursor = null;
        _pointer.Capture(null);
        _external?.Dispose();
        _result.TrySetResult(effect);
    }
}
