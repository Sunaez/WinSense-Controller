using System.Windows.Media;
using WinSense.Core.Config;

namespace WinSense.App;

/// <summary>The colour of each controller in the window: the one chosen for its light bar.</summary>
static class Palette
{
    /// <summary>For controllers without a chosen colour, by number. The same order as the lights use.</summary>
    static readonly uint[] Numbered = [0x6EA8FE, 0xFF8A8A, 0x5FD3A0, 0xF49AD8];

    /// <summary>4.5:1 against the raised parts of the window, for text and thin lines.</summary>
    internal const double Enough = 4.5 * (0.0137 + 0.05) - 0.05;

    // The same colour is always the same brush, so nothing is drawn again without a reason.
    static readonly Dictionary<uint, SolidColorBrush> brushes = [];

    /// <summary>Easy to see on the dark background, which not every light bar colour is. A contrast theme has its own colour for this.</summary>
    public static Brush Accent(int number, PadSettings? settings) =>
        Look.Contrast is { } contrast ? contrast : settings is { LightBar: { Change: true } bar } ? Of(bar) : Brush(Numbered[(Math.Max(number, 1) - 1) & 3]);

    public static Brush Of(LightBar bar) => Brush(Readable(Rgb(bar)));

    static uint Rgb(LightBar bar) => (uint)(bar.Red << 16 | bar.Green << 8 | bar.Blue);

    static SolidColorBrush Brush(uint rgb)
    {
        if (brushes.TryGetValue(rgb, out SolidColorBrush? known)) return known;
        var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        b.Freeze();
        return brushes[rgb] = b;
    }

    /// <summary>The same colour, lightened only as far as needed.</summary>
    internal static uint Readable(uint rgb)
    {
        if (Luminance(rgb) >= Enough) return rgb;
        // In OKLab, lighter keeps the hue. Mixing blue with white would turn it purple.
        double r = Linear(rgb >> 16 & 255), g = Linear(rgb >> 8 & 255), b = Linear(rgb & 255);
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        double light = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        double x = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, y = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        for (; light < 1; light += 0.005)
        {
            // As colourful as the screen can show at this lightness.
            for (double strength = 1; strength >= 0; strength -= 0.02)
            {
                if (FromLab(light, x * strength, y * strength) is not { } c) continue;
                if (Luminance(c) >= Enough) return c;
                break;
            }
        }
        return 0xFFFFFF;
    }

    static uint? FromLab(double light, double x, double y)
    {
        double l = Math.Pow(light + 0.3963377774 * x + 0.2158037573 * y, 3);
        double m = Math.Pow(light - 0.1055613458 * x - 0.0638541728 * y, 3);
        double s = Math.Pow(light - 0.0894841775 * x - 1.2914855480 * y, 3);
        double[] rgb = [4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s, -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s];
        uint all = 0;
        foreach (double v in rgb)
        {
            if (v is < -0.002 or > 1.002) return null;
            double c = Math.Clamp(v, 0, 1);
            all = all << 8 | (uint)Math.Round(255 * (c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055));
        }
        return all;
    }

    internal static double Luminance(uint rgb) => 0.2126 * Linear(rgb >> 16 & 255) + 0.7152 * Linear(rgb >> 8 & 255) + 0.0722 * Linear(rgb & 255);

    static double Linear(uint channel) => channel / 255.0 is var c && c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
}
