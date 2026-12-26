using System.Windows;
using System.Windows.Media;
using WinSense.Core.Input;

namespace WinSense.App;

/// <summary>Where everything is on the drawing of a controller. The drawing itself is our own.</summary>
static class PadShapes
{
    public const double Width = 400, Height = 270;
    public const double StickRadius = 25, CapRadius = 16;
    public static readonly Point LeftStick = new(146, 164), RightStick = new(254, 164);

    public static readonly Geometry Body = Frozen(
        "M200,58 L128,58 C124,50 112,46 98,47 C76,49 62,60 54,82 C38,126 20,182 20,216 C20,246 36,260 54,258 C70,256 80,244 90,226 " +
        "C98,212 106,202 122,200 L278,200 C294,202 302,212 310,226 C320,244 330,256 346,258 C364,260 380,246 380,216 " +
        "C380,182 362,126 346,82 C338,60 324,49 302,47 C288,46 276,50 272,58 Z");
    public static readonly Geometry Touchpad = Frozen("M132,58 L268,58 L262,112 C261,120 256,124 248,124 L152,124 C144,124 139,120 138,112 Z");
    public static readonly Geometry LightLeft = Frozen("M132,60 L138,112 C139,120 144,124 152,124"), LightRight = Frozen("M268,60 L262,112 C261,120 256,124 248,124");
    static readonly Geometry leftTrigger = Frozen("M66,40 C66,18 76,6 96,6 C112,6 120,14 120,28 L120,40 Z");
    static readonly Geometry leftBumper = Frozen("M62,50 C66,42 80,37 98,37 C112,37 122,41 127,50 L127,60 L62,60 Z");
    public static readonly Geometry[] Triggers = [leftTrigger, Mirror(leftTrigger)], Bumpers = [leftBumper, Mirror(leftBumper)];

    /// <summary>What can be pointed at, in the order the keyboard goes through it. The triggers have no button of their own.</summary>
    public static readonly (PadButton? Button, bool Right, Rect Area)[] Spots =
    [
        (null, false, new(66, 6, 54, 30)), (PadButton.L1, false, new(62, 36, 66, 14)),
        (null, true, new(280, 6, 54, 30)), (PadButton.R1, false, new(272, 36, 66, 14)),
        (PadButton.Create, false, new(114, 62, 16, 26)), (PadButton.TouchpadLeft, false, new(134, 58, 66, 66)),
        (PadButton.TouchpadRight, false, new(200, 58, 66, 66)), (PadButton.Options, false, new(270, 62, 16, 26)),
        (PadButton.DpadUp, false, new(86, 80, 16, 20)), (PadButton.DpadLeft, false, new(67, 98, 20, 16)),
        (PadButton.DpadRight, false, new(101, 98, 20, 16)), (PadButton.DpadDown, false, new(86, 112, 16, 20)),
        (PadButton.Triangle, false, Around(306, 84, 11)), (PadButton.Square, false, Around(284, 106, 11)),
        (PadButton.Circle, false, Around(328, 106, 11)), (PadButton.Cross, false, Around(306, 128, 11)),
        (PadButton.L3, false, Around(146, 164, 25)), (PadButton.PS, false, Around(200, 150, 10)),
        (PadButton.Mic, false, new(188, 167, 24, 14)), (PadButton.R3, false, Around(254, 164, 25)),
    ];

    static Rect Around(double x, double y, double r) => new(x - r, y - r, 2 * r, 2 * r);

    static Geometry Mirror(Geometry g)
    {
        Geometry m = g.Clone();
        m.Transform = new MatrixTransform(-1, 0, 0, 1, Width, 0);
        m.Freeze();
        return m;
    }

    static Geometry Frozen(string path)
    {
        Geometry g = Geometry.Parse(path);
        if (g.CanFreeze) g.Freeze();
        return g;
    }
}
