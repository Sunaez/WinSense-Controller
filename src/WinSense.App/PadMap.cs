using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.App;

/// <summary>The large drawing. Pointing at a button says what it does, and clicking it asks to change it.</summary>
sealed class PadMap : UserControl
{
    readonly Canvas canvas = new() { Width = PadShapes.Width, Height = PadShapes.Height };
    readonly TextBlock name = Ui.Text("", "Soft", 12), does = Ui.Text("");
    readonly Border callout;
    readonly List<(Button Spot, PadButton? Button)> spots = [];
    (PadButton? Button, bool Right, Rect Area)? at;

    public GamepadView View { get; } = new() { Width = PadShapes.Width, Height = PadShapes.Height, IsHitTestVisible = false };

    /// <summary>What a button does, in words. Null is asked for the trigger on the left (false) or right (true).</summary>
    public Func<PadButton?, bool, (string Name, string Does)> Describe { get; set; } = (_, _) => ("", "");
    /// <summary>Null for a trigger.</summary>
    public event Action<PadButton?>? Clicked;

    public PadMap()
    {
        canvas.Children.Add(View);
        foreach (var (button, right, area) in PadShapes.Spots)
        {
            var spot = new Button { Style = (Style)Application.Current.Resources["Spot"], Width = area.Width, Height = area.Height };
            Canvas.SetLeft(spot, area.X);
            Canvas.SetTop(spot, area.Y);
            spot.Click += (_, _) => Clicked?.Invoke(button);
            spot.MouseEnter += (_, _) => Point(button, right, area);
            spot.MouseLeave += (_, _) => Unpoint();
            spot.GotKeyboardFocus += (_, _) => Point(button, right, area);
            spot.LostKeyboardFocus += (_, _) => Unpoint();
            canvas.Children.Add(spot);
            spots.Add((spot, button));
        }

        var words = new StackPanel();
        words.Children.Add(name);
        words.Children.Add(does);
        does.FontWeight = FontWeights.SemiBold;
        name.TextWrapping = does.TextWrapping = TextWrapping.NoWrap;
        callout = new Border
        {
            Child = words, Padding = new Thickness(10, 6, 10, 7), CornerRadius = new CornerRadius(5), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            Background = Ui.Brush("Raised"), BorderBrush = Ui.Brush("Edge"), BorderThickness = new Thickness(1),
        };
        canvas.Children.Add(callout);
        // One stop for the Tab key, and the arrow keys go from button to button.
        KeyboardNavigation.SetTabNavigation(canvas, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(canvas, KeyboardNavigationMode.Contained);
        Content = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
        IsTabStop = false;
    }

    /// <summary>Names the buttons again after a change of controller or settings.</summary>
    public void Refresh()
    {
        for (int i = 0; i < spots.Count; i++)
        {
            var (spot, button) = spots[i];
            (string what, string does) = Describe(button, PadShapes.Spots[i].Right);
            spot.Named($"{what}: {does}");
            // A DualShock 4 has no mic button, and its touchpad is one button.
            bool there = View.Model != PadModel.DualShock4 || button is not (PadButton.Mic or PadButton.TouchpadRight);
            spot.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
            if (button == PadButton.TouchpadLeft) spot.Width = View.Model == PadModel.DualShock4 ? 132 : 66;
        }
        // The mouse or keyboard may still be on one.
        if (at is { } p) Point(p.Button, p.Right, p.Area);
        else Unpoint();
    }

    void Point(PadButton? button, bool right, Rect area)
    {
        at = (button, right, area);
        (string what, does.Text) = Describe(button, right);
        name.Text = does.Text == PadNames.Of(XboxButton.None) ? $"{what} does" : $"{what} acts as";
        View.Pointed = button;
        callout.Visibility = Visibility.Visible;
        callout.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size size = callout.DesiredSize;
        const double gap = 8;
        double x = Math.Clamp(area.X + (area.Width - size.Width) / 2, 0, PadShapes.Width - size.Width), y = area.Y + (area.Height - size.Height) / 2;
        Rect[] places = [new(new(x, area.Top - size.Height - gap), size), new(new(area.Right + gap, y), size), new(new(area.Left - size.Width - gap, y), size), new(new(x, area.Bottom + gap), size)];
        // Wherever it covers the least of the other buttons.
        Rect best = places.Where(p => p is { Left: >= 0, Top: >= 0 } && p.Right <= PadShapes.Width && p.Bottom <= PadShapes.Height).MinBy(Covered);
        Canvas.SetLeft(callout, best.X);
        Canvas.SetTop(callout, best.Y);

        static double Covered(Rect place) => PadShapes.Spots.Sum(s => Rect.Intersect(place, s.Area) is { IsEmpty: false } r ? r.Width * r.Height : 0);
    }

    void Unpoint()
    {
        at = null;
        callout.Visibility = Visibility.Collapsed;
        View.Pointed = null;
    }
}
