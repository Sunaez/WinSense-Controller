using WinSense.Core.Config;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class LightColoursTests
{
    static LightBar Bar(int rgb, int brightness = 100) => new() { Change = true, Red = (byte)(rgb >> 16), Green = (byte)(rgb >> 8), Blue = (byte)rgb, Brightness = brightness };
    static int Rgb(LightBar b) => b.Red << 16 | b.Green << 8 | b.Blue;

    [Theory]
    [InlineData(0xFF0000, 0x80FF00, 0x00FFFF, 0x8000FF)] // red: lime, cyan, violet
    [InlineData(0x00FF00, 0x0080FF, 0xFF00FF, 0xFF8000)] // green: azure, magenta, orange
    [InlineData(0x0000FF, 0xFF0080, 0xFFFF00, 0x00FF80)] // blue: pink, yellow, mint
    public void Turbo_colours_are_a_quarter_of_the_wheel_apart(int normal, int slow, int medium, int fast) =>
        Assert.Equal([slow, medium, fast], LightColours.Turbo(Bar(normal)).Select(Rgb));

    [Fact]
    public void Any_colour_gives_four_that_are_easy_to_tell_apart()
    {
        for (int rgb = 0; rgb < 0x1000; rgb += 7)
        {
            LightBar[] all = LightColours.Turbo(Bar((rgb >> 8 & 15) * 17 << 16 | (rgb >> 4 & 15) * 17 << 8 | (rgb & 15) * 17, rgb % 101));
            Assert.All(all, c => Assert.True(Math.Max(c.Red, Math.Max(c.Green, c.Blue)) >= 153 && c.Brightness >= 30));
            for (int i = 0; i < 3; i++)
            {
                LightBar a = all[i], b = all[(i + 1) % 3];
                Assert.True(Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue) > 100, $"{rgb:X3}");
            }
        }
        // White has no hue of its own, but still gets three colours.
        Assert.Equal(3, LightColours.Turbo(Bar(0xFFFFFF)).Distinct().Count());
    }
}
