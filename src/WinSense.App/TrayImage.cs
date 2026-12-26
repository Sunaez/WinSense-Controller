using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinSense.App;

/// <summary>Draws the tray icon at the exact size needed. Every state has its own shape: solid, outline, struck through, or with a badge.</summary>
static class TrayImage
{
    static readonly Geometry Pad = Geometry.Parse(
        "M4.6,3.5 H11.4 C13.9,3.5 15.4,8.6 15.4,11.2 C15.4,13.5 13.3,13.7 12.2,12 L11.2,10.4 H4.8 L3.8,12 C2.7,13.7 0.6,13.5 0.6,11.2 C0.6,8.6 2.1,3.5 4.6,3.5 Z");

    public static byte[] Png(Mark mark, int size, bool lightTaskbar)
    {
        Color ink = lightTaskbar ? Color.FromRgb(0x1A, 0x1C, 0x1F) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        var solid = new SolidColorBrush(ink);
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 16.0, size / 16.0));
            switch (mark)
            {
                case Mark.Working:
                    dc.DrawGeometry(solid, null, Pad);
                    break;
                case Mark.Waiting:
                    dc.DrawGeometry(null, new Pen(solid, 1.3), Shrunk());
                    break;
                case Mark.Off:
                    // The gap beside the line keeps it readable at 16 pixels.
                    dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, 16, 16)), Slash(3.6)));
                    dc.DrawGeometry(null, new Pen(solid, 1.3), Shrunk());
                    dc.Pop();
                    dc.DrawGeometry(solid, null, Slash(1.4));
                    break;
                default:
                    var hole = new EllipseGeometry(new Point(11.6, 11.6), 5.3, 5.3);
                    dc.DrawGeometry(solid, null, new CombinedGeometry(GeometryCombineMode.Exclude, Pad, hole));
                    dc.DrawEllipse(new SolidColorBrush(lightTaskbar ? Color.FromRgb(0xC4, 0x2B, 0x31) : Color.FromRgb(0xF2, 0x65, 0x6A)), null, new Point(11.6, 11.6), 4.4, 4.4);
                    Brush cut = lightTaskbar ? Brushes.White : Brushes.Black;
                    dc.DrawRectangle(cut, null, new Rect(10.9, 8.7, 1.4, 3.4));
                    dc.DrawRectangle(cut, null, new Rect(10.9, 13, 1.4, 1.4));
                    break;
            }
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var stream = new MemoryStream();
        png.Save(stream);
        return stream.ToArray();
    }

    static Geometry Shrunk()
    {
        Geometry g = Pad.Clone();
        g.Transform = new ScaleTransform(0.92, 0.92, 8, 8);
        return g;
    }

    static Geometry Slash(double width) => new LineGeometry(new Point(2, 1.5), new Point(14, 14.5)).GetWidenedPathGeometry(new Pen(Brushes.Black, width));

    /// <summary>The caller destroys the icon with <see cref="DestroyIcon"/>.</summary>
    public static nint Icon(Mark mark, int size, bool lightTaskbar)
    {
        byte[] png = Png(mark, size, lightTaskbar);
        return CreateIconFromResourceEx(png, png.Length, true, 0x30000, size, size, 0);
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern nint CreateIconFromResourceEx(byte[] data, int length, bool icon, int version, int width, int height, uint flags);
    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(nint icon);
}
