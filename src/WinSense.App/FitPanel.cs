using System.Windows;
using System.Windows.Controls;

namespace WinSense.App;

/// <summary>One below the other like a StackPanel, but the drawing gives way so that everything fits without scrolling.</summary>
sealed class FitPanel(FrameworkElement drawing, double smallest) : Panel
{
    double room;

    /// <summary>The height there is to fill.</summary>
    public double Room
    {
        get => room;
        set
        {
            if (room == value) return;
            room = value;
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        double others = 0;
        foreach (UIElement e in InternalChildren)
        {
            if (e == drawing) continue;
            e.Measure(new Size(available.Width, double.PositiveInfinity));
            others += e.DesiredSize.Height;
        }
        drawing.Measure(new Size(available.Width, Math.Max(smallest, room - others)));
        return new Size(double.IsInfinity(available.Width) ? drawing.DesiredSize.Width : available.Width, others + drawing.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        foreach (UIElement e in InternalChildren)
        {
            e.Arrange(new Rect(0, y, final.Width, e.DesiredSize.Height));
            y += e.DesiredSize.Height;
        }
        return final;
    }
}
