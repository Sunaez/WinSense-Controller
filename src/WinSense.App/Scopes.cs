using System.Windows;
using System.Windows.Media;

namespace WinSense.App;

/// <summary>Where a stick really is, and how much of its middle is ignored.</summary>
sealed class StickScope : FrameworkElement
{
    byte x = 128, y = 128;
    int deadZone;
    bool circular;
    Brush colour = Palette.Accent(1, null);

    public StickScope() => (Width, Height, HorizontalAlignment) = (92, 92, HorizontalAlignment.Left);

    public int DeadZone { set { deadZone = value; InvalidateVisual(); } }
    public bool Circular { set { circular = value; InvalidateVisual(); } }
    public Brush Colour { set { colour = value; InvalidateVisual(); } }

    public void Show(byte x, byte y)
    {
        if ((x, y) == (this.x, this.y)) return;
        (this.x, this.y) = (x, y);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        const double r = 45, dot = 5;
        var centre = new Point(46, 46);
        double dx = (x - 127.5) / 127.5, dy = (y - 127.5) / 127.5, distance = Math.Sqrt(dx * dx + dy * dy);
        var edge = new Pen(Ui.Brush("Edge"), 1);
        // The outline is as far as the stick can reach.
        if (circular) dc.DrawEllipse(Ui.Brush("Back"), edge, centre, r, r);
        else dc.DrawRoundedRectangle(Ui.Brush("Back"), edge, new Rect(1, 1, 2 * r, 2 * r), 14, 14);
        if (deadZone > 0) dc.DrawEllipse(Ui.Brush("Zone"), null, centre, r * deadZone / 100, r * deadZone / 100);
        double fit = (circular && distance > 1 ? 1 / distance : 1) * (r - dot);
        bool counts = distance * 100 > deadZone && distance > 0.03;
        dc.DrawEllipse(counts ? colour : Ui.Brush("Soft"), null, new Point(46 + dx * fit, 46 + dy * fit), dot, dot);
    }
}

/// <summary>How far a trigger is pulled, with the part that is ignored and the point where it counts as fully pressed.</summary>
sealed class TriggerScope : FrameworkElement
{
    byte value;
    int deadZone, full = 100;
    Brush colour = Palette.Accent(1, null);

    public TriggerScope() => Height = 18;

    public int DeadZone { set { deadZone = value; InvalidateVisual(); } }
    public int Full { set { full = value; InvalidateVisual(); } }
    public Brush Colour { set { colour = value; InvalidateVisual(); } }

    public void Show(byte value)
    {
        if (value == this.value) return;
        this.value = value;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        var area = new Rect(0.5, 2.5, Math.Max(0, w - 1), 13);
        dc.PushClip(new RectangleGeometry(area, 4, 4));
        dc.DrawRectangle(Ui.Brush("Back"), null, area);
        dc.DrawRectangle(Ui.Brush("Zone"), null, new Rect(0, 0, w * deadZone / 100, 18));
        double pulled = w * value / 255;
        if (value * 100 > deadZone * 255) dc.DrawRectangle(colour, null, new Rect(0, 0, pulled, 18));
        else if (value > 0) dc.DrawRectangle(Ui.Brush("Soft"), null, new Rect(0, 0, pulled, 18));
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(Ui.Brush("Edge"), 1), area, 4, 4);
        if (full < 100) dc.DrawRectangle(Ui.Brush("Ink"), null, new Rect(w * full / 100 - 1, 0, 2, 18));
    }
}
