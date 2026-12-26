namespace WinSense.Core.Output;

/// <summary>
/// Dead zones, in percent of full travel. At 0% the result is exactly the prototype's. Above that, anything inside the
/// zone reads as centred or released, and the rest is stretched so the stick still reaches its full range.
/// </summary>
public static class DeadZone
{
    public static void Stick(byte rawX, byte rawY, int percent, out short x, out short y)
    {
        if (percent <= 0)
        {
            x = (short)(rawX * 257 - 32768);
            y = (short)(32767 - rawY * 257); // the DualSense counts down the screen, Xbox counts up
            return;
        }

        // The zone is a circle, so a diagonal push is treated the same as a straight one.
        double dx = (rawX - 127.5) / 127.5, dy = (127.5 - rawY) / 127.5;
        double distance = Math.Sqrt(dx * dx + dy * dy), zone = percent / 100.0;
        if (distance <= zone)
        {
            x = 0;
            y = 0;
            return;
        }
        double scale = (distance - zone) / (1 - zone) / distance;
        x = ToShort(dx * scale);
        y = ToShort(dy * scale);
    }

    /// <summary>Pulls the corners in, so a stick reaches equally far in every direction. Nothing inside the circle changes.</summary>
    public static void Circle(ref short x, ref short y)
    {
        double dx = (x + 0.5) / 32767.5, dy = (y + 0.5) / 32767.5, distance = dx * dx + dy * dy;
        if (distance <= 1) return;
        double scale = 1 / Math.Sqrt(distance);
        x = ToShort(dx * scale);
        y = ToShort(dy * scale);
    }

    /// <param name="fullPress">The percent of travel that already counts as fully pressed. Always kept above the dead zone.</param>
    public static byte Trigger(byte raw, int percent, int fullPress = 100)
    {
        if (percent <= 0 && fullPress >= 100) return raw;
        double zone = Math.Max(percent, 0) * 2.55, full = Math.Clamp(fullPress, Math.Max(percent, 0) + 5, 100) * 2.55;
        if (raw <= zone) return 0;
        return raw >= full ? (byte)255 : (byte)Math.Round((raw - zone) / (full - zone) * 255);
    }

    // The same scale as the 0% formula: -1 is -32768 and 1 is 32767.
    static short ToShort(double v) => (short)Math.Clamp(Math.Round(v * 32767.5 - 0.5), short.MinValue, short.MaxValue);
}
