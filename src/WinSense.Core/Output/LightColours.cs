using WinSense.Core.Config;

namespace WinSense.Core.Output;

/// <summary>What the light bar shows when it isn't simply the chosen colour. The app uses it to show the same.</summary>
public static class LightColours
{
    /// <summary>The controller can't be asked for its own colour, so blue, which is what it normally shows, stands in for it.</summary>
    public static readonly LightBar Usual = new() { Change = true, Blue = 64 };

    // A DualShock 4 has no number lights, so it gets the colours a PS4 uses for players 1 to 4, not too bright.
    static readonly LightBar[] numbered =
    [
        Usual, new() { Change = true, Red = 64, Blue = 0 }, new() { Change = true, Green = 64, Blue = 0 }, new() { Change = true, Red = 64, Blue = 48 },
    ];

    public static LightBar ForNumber(int number) => numbered[(number - 1) & 3];

    /// <summary>
    /// The colours for turbo steps 1 to 3: with the normal colour they make a tetrad, four colours evenly spread around
    /// the colour wheel. Always strong and bright enough to tell apart, however pale or dark the normal colour is.
    /// </summary>
    public static LightBar[] Turbo(LightBar normal)
    {
        double r = normal.Red / 255.0, g = normal.Green / 255.0, b = normal.Blue / 255.0;
        double value = Math.Max(r, Math.Max(g, b)), range = value - Math.Min(r, Math.Min(g, b));
        double saturation = value == 0 ? 0 : range / value;
        double hue = saturation < 0.1 ? 240 // white, grey and black have no place on the wheel, so blue's is used
            : value == r ? 60 * ((g - b) / range) : value == g ? 60 * ((b - r) / range + 2) : 60 * ((r - g) / range + 4);
        (saturation, value) = (Math.Max(saturation, 0.8), Math.Max(value, 0.6));
        int brightness = Math.Max(normal.Brightness, 30);
        return [Step(90), Step(180), Step(270)];

        LightBar Step(int degrees)
        {
            double place = (hue + degrees + 360) % 360 / 60;
            byte Channel(int n)
            {
                double k = (n + place) % 6;
                return (byte)Math.Round(255 * (value - value * saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
            }
            return new LightBar { Change = true, Red = Channel(5), Green = Channel(3), Blue = Channel(1), Brightness = brightness };
        }
    }
}
