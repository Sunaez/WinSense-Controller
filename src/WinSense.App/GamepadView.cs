using System.Windows;
using System.Windows.Media;
using WinSense.Core.Input;
using WinSense.Core.Ipc;

namespace WinSense.App;

/// <summary>A drawing of a controller that moves and lights up as the real one is used.</summary>
sealed class GamepadView : Drawn
{
    PadModel model;
    LiveInput? input;
    Brush colour = Palette.Accent(1, null);
    int number;
    PadButton? pointed;
    IReadOnlySet<PadButton> changed = new HashSet<PadButton>();

    /// <summary>A DualShock 4 has no mic button and one touchpad button. An Edge has four buttons more.</summary>
    public PadModel Model { get => model; set => Set(ref model, value); }
    /// <summary>Null when there is nothing to show.</summary>
    public LiveInput? Input { get => input; set => Set(ref input, value); }
    /// <summary>The light bar beside the touchpad, and whatever is being used.</summary>
    public Brush Colour { get => colour; set => Set(ref colour, value); }
    /// <summary>Shown the way the controller does it, on the small lights below the touchpad. 0 for none.</summary>
    public int Number { get => number; set => Set(ref number, value); }
    /// <summary>The button the mouse or the keyboard is on.</summary>
    public PadButton? Pointed { get => pointed; set => Set(ref pointed, value); }
    /// <summary>Buttons that don't do what they normally do. They get a brighter outline.</summary>
    public IReadOnlySet<PadButton> Changed { get => changed; set => Set(ref changed, value); }

    void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        double scale = Math.Min(available.Width / PadShapes.Width, available.Height / PadShapes.Height);
        if (double.IsInfinity(scale)) scale = 1;
        return new Size(PadShapes.Width * scale, PadShapes.Height * scale);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth / PadShapes.Width, ActualHeight / PadShapes.Height);
        if (scale <= 0) return;
        dc.PushTransform(new TranslateTransform((ActualWidth - PadShapes.Width * scale) / 2, 0));
        dc.PushTransform(new ScaleTransform(scale, scale));

        // Lines keep a readable width in the small pictures too.
        double thin = Math.Max(1.5, 1 / scale);
        Brush shell = Ui.Brush("Shell"), hole = Ui.Brush("Back"), ink = Ui.Brush("Ink");
        var line = new Pen(Ui.Brush("Edge"), thin) { LineJoin = PenLineJoin.Round };
        var changedLine = new Pen(ink, thin * 1.35) { LineJoin = PenLineJoin.Round };
        var pointedLine = new Pen(colour, thin * 1.9) { LineJoin = PenLineJoin.Round };
        Pen Line(PadButton b) => pointed == b ? pointedLine : changed.Contains(b) ? changedLine : line;
        Brush Fill(PadButton b, Brush normal) => Pressed(b) ? colour : normal;
        void Pill(PadButton b, double x, double y, double w, double h, double r) => dc.DrawRoundedRectangle(Fill(b, hole), Line(b), new Rect(x, y, w, h), r, r);
        void Dot(PadButton b, double x, double y, double r) => dc.DrawEllipse(Fill(b, hole), Line(b), new Point(x, y), r, r);

        for (int side = 0; side < 2; side++)
        {
            int value = side == 0 ? input?.LeftTrigger ?? 0 : input?.RightTrigger ?? 0;
            dc.DrawGeometry(shell, null, PadShapes.Triggers[side]);
            double height = 34 * value / 255.0;
            dc.PushClip(new RectangleGeometry(new Rect(0, 40 - height, PadShapes.Width, height)));
            dc.DrawGeometry(colour, null, PadShapes.Triggers[side]);
            dc.Pop();
            dc.DrawGeometry(null, Line(side == 0 ? PadButton.L2 : PadButton.R2), PadShapes.Triggers[side]);
        }
        bool edge = model == PadModel.DualSenseEdge;
        if (edge)
        {
            dc.DrawGeometry(Fill(PadButton.BackLeft, hole), Line(PadButton.BackLeft), PadShapes.BackButtons[0]);
            dc.DrawGeometry(Fill(PadButton.BackRight, hole), Line(PadButton.BackRight), PadShapes.BackButtons[1]);
        }
        dc.DrawGeometry(Fill(PadButton.L1, shell), Line(PadButton.L1), PadShapes.Bumpers[0]);
        dc.DrawGeometry(Fill(PadButton.R1, shell), Line(PadButton.R1), PadShapes.Bumpers[1]);
        dc.DrawGeometry(shell, line, PadShapes.Body);

        dc.DrawGeometry(hole, line, PadShapes.Touchpad);
        bool one = model == PadModel.DualShock4;
        TouchpadSide(PadButton.TouchpadLeft, Pressed(PadButton.TouchpadLeft) || Pressed(PadButton.Touchpad), 132, one ? 136 : 68);
        if (!one) TouchpadSide(PadButton.TouchpadRight, Pressed(PadButton.TouchpadRight), 200, 68);
        if (!one) dc.DrawLine(new Pen(Ui.Brush("Line"), thin), new Point(200, 60), new Point(200, 122));
        var glow = new Pen(colour, thin * 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, glow, PadShapes.LightLeft);
        dc.DrawGeometry(null, glow, PadShapes.LightRight);
        if (number is >= 1 and <= 4 && model != PadModel.DualShock4)
        {
            string lights = number switch { 1 => "..x..", 2 => ".x.x.", 3 => "x.x.x", _ => "xx.xx" };
            for (int i = 0; i < 5; i++)
                if (lights[i] == 'x') dc.DrawEllipse(ink, null, new Point(184 + 8 * i, 131), 1.7, 1.7);
        }

        Pill(PadButton.Create, 118, 66, 8, 18, 4);
        Pill(PadButton.Options, 274, 66, 8, 18, 4);
        Pill(PadButton.DpadUp, 86, 81, 16, 19, 4);
        Pill(PadButton.DpadDown, 86, 112, 16, 19, 4);
        Pill(PadButton.DpadLeft, 67, 98, 19, 16, 4);
        Pill(PadButton.DpadRight, 102, 98, 19, 16, 4);
        Dot(PadButton.Triangle, 306, 84, 10.5);
        Dot(PadButton.Cross, 306, 128, 10.5);
        Dot(PadButton.Square, 284, 106, 10.5);
        Dot(PadButton.Circle, 328, 106, 10.5);
        Stick(PadShapes.LeftStick, input?.LeftX ?? 128, input?.LeftY ?? 128, PadButton.L3);
        Stick(PadShapes.RightStick, input?.RightX ?? 128, input?.RightY ?? 128, PadButton.R3);
        Dot(PadButton.PS, 200, 150, 9);
        if (!one) Pill(PadButton.Mic, 190, 170, 20, 8, 4);
        if (edge)
        {
            Pill(PadButton.FnLeft, PadShapes.FnLeft.X, PadShapes.FnLeft.Y, PadShapes.FnLeft.Width, PadShapes.FnLeft.Height, 4);
            Pill(PadButton.FnRight, PadShapes.FnRight.X, PadShapes.FnRight.Y, PadShapes.FnRight.Width, PadShapes.FnRight.Height, 4);
        }
        dc.Pop();
        dc.Pop();

        void TouchpadSide(PadButton b, bool down, double x, double width)
        {
            if (!down && pointed != b && !changed.Contains(b)) return;
            dc.PushClip(PadShapes.Touchpad);
            var area = new Rect(x, 58, width, 66);
            if (down) dc.DrawRectangle(colour, null, area);
            else dc.DrawRoundedRectangle(null, Line(b), new Rect(x + (x < 200 ? 10 : 4), 63, width == 68 ? 54 : 116, 55), 5, 5);
            dc.Pop();
        }

        void Stick(Point centre, byte x, byte y, PadButton press)
        {
            const double travel = 9;
            bool moved = Math.Abs(x - 128) > 12 || Math.Abs(y - 128) > 12;
            var cap = new Point(centre.X + (x - 128) / 128.0 * travel, centre.Y + (y - 128) / 128.0 * travel);
            dc.DrawEllipse(hole, line, centre, PadShapes.StickRadius, PadShapes.StickRadius);
            dc.DrawEllipse(Fill(press, shell), moved ? new Pen(colour, thin * 1.7) : Line(press), cap, PadShapes.CapRadius, PadShapes.CapRadius);
        }
    }

    bool Pressed(PadButton b) => input is not null && (input.Buttons & (1u << (int)b)) != 0;
}
