using System.Windows;
using System.Windows.Media;

namespace WinSense.App;

/// <summary>The state as a shape as well as a colour: tick, ring, bar, triangle or cross.</summary>
sealed class StatusMark : FrameworkElement
{
    Mark mark;

    public Mark Mark
    {
        get => mark;
        set { mark = value; InvalidateVisual(); }
    }

    public StatusMark() => (Width, Height) = (28, 28);

    protected override void OnRender(DrawingContext dc)
    {
        Brush colour = Ui.Brush(mark switch
        {
            Mark.Working => "Good",
            Mark.Waiting => "Accent",
            Mark.Off => "Soft",
            Mark.Attention => "Attention",
            _ => "Bad",
        });
        Pen line = Stroke(colour), cut = Stroke(Ui.Brush("Back"));
        var centre = new Point(14, 14);
        switch (mark)
        {
            case Mark.Working:
                dc.DrawEllipse(colour, null, centre, 13, 13);
                dc.DrawGeometry(null, cut, Geometry.Parse("M8.5,14.5 L12.5,18.5 L19.5,10.5"));
                break;
            case Mark.Waiting:
                dc.DrawEllipse(null, line, centre, 11.5, 11.5);
                dc.DrawEllipse(colour, null, centre, 3, 3);
                break;
            case Mark.Off:
                dc.DrawEllipse(null, line, centre, 11.5, 11.5);
                dc.DrawLine(line, new Point(9, 14), new Point(19, 14));
                break;
            case Mark.Attention:
                dc.DrawGeometry(colour, new Pen(colour, 2) { LineJoin = PenLineJoin.Round }, Geometry.Parse("M14,3 L26,24 L2,24 Z"));
                dc.DrawLine(cut, new Point(14, 10), new Point(14, 16));
                dc.DrawEllipse(cut.Brush, null, new Point(14, 20.2), 1.5, 1.5);
                break;
            default:
                dc.DrawEllipse(colour, null, centre, 13, 13);
                dc.DrawGeometry(null, cut, Geometry.Parse("M9.5,9.5 L18.5,18.5 M18.5,9.5 L9.5,18.5"));
                break;
        }
    }

    static Pen Stroke(Brush b) => new(b, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
}
