using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using StarterNG.Domain.Settings;

namespace StarterNG.Controls;

/// <summary>
/// The picture of a cab screen as a board with the part a window shows marked on it: dragged by its middle the part
/// moves, by its lower right corner it changes its size, and dragged elsewhere a new one is drawn.
/// </summary>
public sealed class ScreenPartBoard : Control
{
    private const double Grip = 12;
    private const int Lines = 8;

    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#15181C"));
    private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#6641C400"));
    private static readonly IBrush Edge = new SolidColorBrush(Color.Parse("#41C400"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#2C333A")));
    private static readonly IPen EdgePen = new Pen(Edge, 2);

    private enum Drag
    {
        None,
        Move,
        Resize
    }

    private Drag _drag;
    private Point _from;
    private ScreenPart _before;
    private ScreenPart _part = ScreenPart.Whole;

    /// <summary>The part changed by the mouse; set from the code it is told by nobody.</summary>
    public event Action<ScreenPart>? PartDragged;

    public ScreenPart Part
    {
        get => _part;
        set
        {
            _part = value.Inside();
            InvalidateVisual();
        }
    }

    private Rect Marked => new(_part.Left * Bounds.Width, _part.Top * Bounds.Height,
                               _part.Width * Bounds.Width, _part.Height * Bounds.Height);

    private Rect GripOf(Rect marked) => new(marked.Right - Grip, marked.Bottom - Grip, Grip, Grip);

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.FillRectangle(Back, all);
        for (int i = 1; i < Lines; i++)
        {
            double x = all.Width * i / Lines, y = all.Height * i / Lines;
            context.DrawLine(GridPen, new Point(x, 0), new Point(x, all.Height));
            context.DrawLine(GridPen, new Point(0, y), new Point(all.Width, y));
        }
        context.DrawRectangle(GridPen, all.Deflate(0.5));
        context.DrawRectangle(Fill, EdgePen, Marked.Deflate(1));
        context.FillRectangle(Edge, GripOf(Marked));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        Press(e.GetPosition(this));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        DragTo(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = Drag.None;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = Drag.None;
    }

    internal void Press(Point at)
    {
        _from = at;
        _before = _part;
        bool whole = _part == ScreenPart.Whole;
        if (GripOf(Marked).Contains(at))
        {
            _drag = Drag.Resize;
        }
        else if (!whole && Marked.Contains(at))
        {
            _drag = Drag.Move;
        }
        else
        {
            // A new part grows from here; until the mouse moves the old one stays.
            _drag = Drag.Resize;
            _before = new ScreenPart(Share(at.X, Bounds.Width), Share(at.Y, Bounds.Height), 0, 0);
        }
    }

    internal void DragTo(Point at)
    {
        if (_drag == Drag.None || at == _from || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        double x = (at.X - _from.X) / Bounds.Width, y = (at.Y - _from.Y) / Bounds.Height;
        Part = _drag == Drag.Move
            ? _before with { Left = _before.Left + x, Top = _before.Top + y }
            : Between(_before.Left, _before.Left + _before.Width + x, _before.Top, _before.Top + _before.Height + y);
        PartDragged?.Invoke(Part);
    }

    private static double Share(double at, double of) => of > 0 ? Math.Clamp(at / of, 0, 1) : 0;

    private static ScreenPart Between(double x0, double x1, double y0, double y1)
    {
        x1 = Math.Clamp(x1, 0, 1);
        y1 = Math.Clamp(y1, 0, 1);
        return new ScreenPart(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0));
    }
}
