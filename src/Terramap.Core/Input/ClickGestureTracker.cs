namespace Terramap.Core.Input;

/// <summary>
/// Turns pointer press/move/release into a drag or click without borrowing
/// WPF's platform threshold, so the 4-DIP decision can be tested in Core.
/// </summary>
public sealed class ClickGestureTracker
{
    public const double DragThresholdDips = 4.0;

    private bool _pressed;
    private bool _dragging;
    private double _pressX;
    private double _pressY;

    public bool IsPressed => _pressed;
    public bool IsDragging => _dragging;
    public bool IsClickCandidate => _pressed && !_dragging;

    public void Press(double x, double y)
    {
        _pressed = true;
        _dragging = false;
        _pressX = x;
        _pressY = y;
    }

    public void Move(double x, double y)
    {
        if (!_pressed || _dragging) return;
        double dx = x - _pressX;
        double dy = y - _pressY;
        if (dx * dx + dy * dy >= DragThresholdDips * DragThresholdDips)
            _dragging = true;
    }

    public bool Release()
    {
        bool isClick = IsClickCandidate;
        _pressed = false;
        _dragging = false;
        return isClick;
    }

    public void Cancel()
    {
        _pressed = false;
        _dragging = false;
    }
}
