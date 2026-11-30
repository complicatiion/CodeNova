using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace CodeNova.App.Controls;

/// <summary>
/// Browser-style auto scroll for every scrollable area (editor, settings, lists): press the mouse wheel, move the
/// mouse up or down – the further away, the faster. Ends with any click, Escape, or on release after a drag
/// (press-hold-drag also works).
/// </summary>
public static class AutoScroll
{
    private const double DeadZone = 8;
    private static ScrollViewer? _target;
    private static TopLevel? _top;
    private static Point _origin;
    private static Point _current;
    private static bool _moved;
    private static Cursor? _previousCursor;
    private static readonly DispatcherTimer Timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };

    public static void Install()
    {
        // Bubbling with handled events too: the innermost scroll viewer that can scroll wins.
        InputElement.PointerPressedEvent.AddClassHandler<ScrollViewer>(OnPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        Timer.Tick += (_, _) => Step();
    }

    private static bool CanScroll(ScrollViewer s) =>
        s.Extent.Height > s.Viewport.Height + 1 || s.Extent.Width > s.Viewport.Width + 1;

    private static PointerPressedEventArgs? _endingClick;

    private static void OnPressed(ScrollViewer viewer, PointerPressedEventArgs e)
    {
        // The click that ended auto scroll must not start it again.
        if (ReferenceEquals(e, _endingClick)) return;
        if (_target is not null)
        {
            Stop();
            e.Handled = true;
            return;
        }

        if (e.GetCurrentPoint(viewer).Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed || !CanScroll(viewer)) return;
        if (TopLevel.GetTopLevel(viewer) is not { } top) return;

        _target = viewer;
        _top = top;
        _origin = _current = e.GetPosition(top);
        _moved = false;
        _previousCursor = top.Cursor;
        top.Cursor = new Cursor(viewer.Extent.Height > viewer.Viewport.Height + 1 ? StandardCursorType.SizeNorthSouth : StandardCursorType.SizeWestEast);
        top.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.PointerPressedEvent, OnAnyPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (top is WindowBase window) window.Deactivated += OnDeactivated;
        Timer.Start();
        e.Handled = true;
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_top is null) return;
        _current = e.GetPosition(_top);
        if (Math.Abs(_current.Y - _origin.Y) > DeadZone || Math.Abs(_current.X - _origin.X) > DeadZone) _moved = true;
    }

    /// <summary>Press-hold-drag: releasing the wheel after moving ends it; a plain click keeps it running.</summary>
    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle && _moved) Stop();
    }

    /// <summary>Any click anywhere ends auto scroll and is swallowed.</summary>
    private static void OnAnyPress(object? sender, PointerPressedEventArgs e)
    {
        _endingClick = e;
        Stop();
        e.Handled = true;
    }

    private static void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Stop();
        e.Handled = true;
    }

    private static void OnDeactivated(object? sender, EventArgs e) => Stop();

    private static double Speed(double distance)
    {
        var d = Math.Abs(distance) - DeadZone;
        if (d <= 0) return 0;
        return Math.Sign(distance) * Math.Min(120, Math.Pow(d, 1.25) * 0.12);
    }

    private static void Step()
    {
        if (_target is not { } t || !t.IsEffectivelyVisible)
        {
            Stop();
            return;
        }

        var dy = Speed(_current.Y - _origin.Y);
        var dx = Speed(_current.X - _origin.X);
        if (dx == 0 && dy == 0) return;
        var maxX = Math.Max(0, t.Extent.Width - t.Viewport.Width);
        var maxY = Math.Max(0, t.Extent.Height - t.Viewport.Height);
        t.Offset = new Vector(Math.Clamp(t.Offset.X + dx, 0, maxX), Math.Clamp(t.Offset.Y + dy, 0, maxY));
    }

    public static void Stop()
    {
        Timer.Stop();
        if (_top is not null)
        {
            _top.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
            _top.RemoveHandler(InputElement.PointerReleasedEvent, OnReleased);
            _top.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            _top.RemoveHandler(InputElement.PointerPressedEvent, OnAnyPress);
            if (_top is WindowBase window) window.Deactivated -= OnDeactivated;
            _top.Cursor = _previousCursor;
        }

        _target = null;
        _top = null;
    }
}
