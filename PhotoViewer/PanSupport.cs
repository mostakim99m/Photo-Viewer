using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace PhotoViewer;

/// <summary>A Grid that can change the mouse cursor (WinUI only allows that from a subclass).</summary>
public sealed class CursorGrid : Grid
{
    private InputSystemCursorShape _shape = InputSystemCursorShape.Arrow;

    public void SetCursor(InputSystemCursorShape shape)
    {
        if (_shape == shape) return;
        _shape = shape;
        ProtectedCursor = InputSystemCursor.Create(shape);
    }
}

/// <summary>
/// Lets the mouse drag a zoomed-in photo around inside a ScrollViewer (touch already does this).
/// Shows the "move" cursor whenever there is something to drag.
/// </summary>
public sealed class MousePanner
{
    private readonly ScrollViewer _scroller;
    private readonly CursorGrid _cursorHost;
    private bool _panning;
    private Point _start;
    private double _startH, _startV;

    public MousePanner(ScrollViewer scroller, CursorGrid cursorHost)
    {
        _scroller = scroller;
        _cursorHost = cursorHost;
        // handledEventsToo: the ScrollViewer marks mouse presses as handled itself.
        scroller.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        scroller.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        scroller.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        scroller.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnCaptureLost), true);
        scroller.ViewChanged += (_, _) => UpdateCursor();
        scroller.SizeChanged += (_, _) => UpdateCursor();
    }

    public bool IsPanning => _panning;

    private bool CanPan => _scroller.ScrollableWidth > 0.5 || _scroller.ScrollableHeight > 0.5;

    public void UpdateCursor() =>
        _cursorHost.SetCursor(CanPan ? InputSystemCursorShape.SizeAll : InputSystemCursorShape.Arrow);

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        var point = e.GetCurrentPoint(_scroller);
        if (!point.Properties.IsLeftButtonPressed || !CanPan) return;

        _panning = true;
        _start = point.Position;
        _startH = _scroller.HorizontalOffset;
        _startV = _scroller.VerticalOffset;
        _scroller.CapturePointer(e.Pointer);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_panning) return;
        var p = e.GetCurrentPoint(_scroller).Position;
        _scroller.ChangeView(_startH - (p.X - _start.X), _startV - (p.Y - _start.Y), null, true);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        _scroller.ReleasePointerCapture(e.Pointer);
    }

    private void OnCaptureLost(object sender, PointerRoutedEventArgs e) => _panning = false;
}
