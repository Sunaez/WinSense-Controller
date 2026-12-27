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

    // Only on a DualSense Edge. The back buttons are behind the body, so just their ends can be seen between the grips.
    static readonly Geometry leftBack = Frozen("M101,190 L122,190 L122,220 C122,230 116,236 109,236 C103,236 99,231 99,224 Z");
    public static readonly Geometry[] BackButtons = [leftBack, Mirror(leftBack)];
    public static readonly Rect FnLeft = new(133, 194, 26, 11), FnRight = new(241, 194, 26, 11);

    /// <summary>What can be pointed at, in the order the keyboard goes through it.</summary>
    public static readonly (PadButton Button, Rect Area)[] Spots =
    [
        (PadButton.L2, new(66, 6, 54, 30)), (PadButton.L1, new(62, 36, 66, 14)),
        (PadButton.R2, new(280, 6, 54, 30)), (PadButton.R1, new(272, 36, 66, 14)),
        (PadButton.Create, new(114, 62, 16, 26)), (PadButton.TouchpadLeft, new(134, 58, 66, 66)),
        (PadButton.TouchpadRight, new(200, 58, 66, 66)), (PadButton.Options, new(270, 62, 16, 26)),
        (PadButton.DpadUp, new(86, 80, 16, 20)), (PadButton.DpadLeft, new(67, 98, 20, 16)),
        (PadButton.DpadRight, new(101, 98, 20, 16)), (PadButton.DpadDown, new(86, 112, 16, 20)),
        (PadButton.Triangle, Around(306, 84, 11)), (PadButton.Square, Around(284, 106, 11)),
        (PadButton.Circle, Around(328, 106, 11)), (PadButton.Cross, Around(306, 128, 11)),
        (PadButton.L3, Around(146, 164, 25)), (PadButton.PS, Around(200, 150, 10)),
        (PadButton.Mic, new(188, 167, 24, 14)), (PadButton.R3, Around(254, 164, 25)),
        (PadButton.BackLeft, new(98, 206, 26, 32)), (PadButton.FnLeft, new(130, 191, 32, 17)),
        (PadButton.FnRight, new(238, 191, 32, 17)), (PadButton.BackRight, new(276, 206, 26, 32)),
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
