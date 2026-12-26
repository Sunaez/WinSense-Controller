using System.Windows;
using System.Windows.Media;
using WinSense.Core.Input;
using WinSense.Core.Ipc;

namespace WinSense.App;

/// <summary>An original drawing of a gamepad that lights up as it is used.</summary>
sealed class GamepadView : FrameworkElement
{
    const double DrawingWidth = 320, DrawingHeight = 204;

    static readonly Geometry Body = Geometry.Parse(
        "M104,50 C82,46 62,52 52,72 C36,104 22,150 24,176 C26,200 50,204 66,184 L88,158 C94,150 100,148 110,148 " +
        "L210,148 C220,148 226,150 232,158 L254,184 C270,204 294,200 296,176 C298,150 284,104 268,72 C258,52 238,46 216,50 Z");

    LiveInput? input;

    /// <summary>Null when there is nothing to show.</summary>
    public LiveInput? Input
    {
        get => input;
        set { input = value; InvalidateVisual(); }
    }

    protected override Size MeasureOverride(Size available)
    {
        double scale = Math.Min(available.Width / DrawingWidth, available.Height / DrawingHeight);
        if (double.IsInfinity(scale)) scale = 1;
        return new Size(DrawingWidth * scale, DrawingHeight * scale);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth / DrawingWidth, ActualHeight / DrawingHeight);
        if (scale <= 0) return;
        dc.PushTransform(new ScaleTransform(scale, scale));

        Brush lit = Ui.Brush("Accent"), panel = Ui.Brush("Raised");
        var outline = new Pen(Ui.Brush(input is null ? "Edge" : "Soft"), 1.75) { LineJoin = PenLineJoin.Round };
        Brush Fill(DualSenseButton b) => Pressed(b) ? lit : panel;
        void Pill(DualSenseButton b, double x, double y, double w, double h, double r) => dc.DrawRoundedRectangle(Fill(b), outline, new Rect(x, y, w, h), r, r);
        void Dot(DualSenseButton b, double x, double y, double r) => dc.DrawEllipse(Fill(b), outline, new Point(x, y), r, r);

        Trigger(dc, outline, panel, lit, 64, input?.LeftTrigger ?? 0);
        Trigger(dc, outline, panel, lit, 214, input?.RightTrigger ?? 0);
        Pill(DualSenseButton.L1, 62, 32, 46, 9, 4);
        Pill(DualSenseButton.R1, 212, 32, 46, 9, 4);
        dc.DrawGeometry(panel, outline, Body);

        Pill(DualSenseButton.Touchpad, 121, 56, 78, 38, 5);
        Pill(DualSenseButton.Create, 107, 58, 6, 13, 3);
        Pill(DualSenseButton.Options, 207, 58, 6, 13, 3);

        Pill(DualSenseButton.DpadUp, 72, 68, 12, 14, 3);
        Pill(DualSenseButton.DpadDown, 72, 94, 12, 14, 3);
        Pill(DualSenseButton.DpadLeft, 58, 82, 14, 12, 3);
        Pill(DualSenseButton.DpadRight, 84, 82, 14, 12, 3);
        Dot(DualSenseButton.Triangle, 242, 71, 7.5);
        Dot(DualSenseButton.Cross, 242, 105, 7.5);
        Dot(DualSenseButton.Square, 225, 88, 7.5);
        Dot(DualSenseButton.Circle, 259, 88, 7.5);

        Stick(dc, outline, panel, lit, 116, input?.LeftX ?? 128, input?.LeftY ?? 128, Pressed(DualSenseButton.L3));
        Stick(dc, outline, panel, lit, 204, input?.RightX ?? 128, input?.RightY ?? 128, Pressed(DualSenseButton.R3));
        Dot(DualSenseButton.PS, 160, 112, 6.5);
        Pill(DualSenseButton.Mic, 153, 128, 14, 6, 3);
        dc.Pop();
    }

    bool Pressed(DualSenseButton b) => input is not null && (input.Buttons & (1u << (int)b)) != 0;

    static void Trigger(DrawingContext dc, Pen outline, Brush panel, Brush lit, double x, byte value)
    {
        var area = new Rect(x, 6, 42, 21);
        dc.DrawRoundedRectangle(panel, null, area, 6, 6);
        if (value > 0)
        {
            double height = area.Height * value / 255;
            dc.PushClip(new RectangleGeometry(new Rect(x, area.Bottom - height, area.Width, height)));
            dc.DrawRoundedRectangle(lit, null, area, 6, 6);
            dc.Pop();
        }
        dc.DrawRoundedRectangle(null, outline, area, 6, 6);
    }

    static void Stick(DrawingContext dc, Pen outline, Brush panel, Brush lit, double x, byte horizontal, byte vertical, bool pressed)
    {
        const double y = 126, travel = 6;
        double dx = (horizontal - 128) / 128.0 * travel, dy = (vertical - 128) / 128.0 * travel;
        bool moved = Math.Abs(horizontal - 128) > 12 || Math.Abs(vertical - 128) > 12;
        dc.DrawEllipse(panel, outline, new Point(x, y), 18, 18);
        dc.DrawEllipse(pressed ? lit : panel, moved ? new Pen(lit, 2.5) : outline, new Point(x + dx, y + dy), 10.5, 10.5);
    }
}
