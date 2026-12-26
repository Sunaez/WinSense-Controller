using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinSense.App;

/// <summary>Short ways to build the few kinds of element the pages use.</summary>
static class Ui
{
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public static TextBlock Text(string text, string brush = "Ink", double size = 14) =>
        new() { Text = text, Foreground = Brush(brush), FontSize = size, TextWrapping = TextWrapping.Wrap };

    public static TextBlock Heading(string text)
    {
        TextBlock t = Text(text, size: 16);
        t.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        return t;
    }

    public static Button Button(string text, Action click, bool primary = false)
    {
        var b = new Button { Content = text };
        if (primary) b.Style = (Style)Application.Current.Resources["Primary"];
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Text that a screen reader reads out when it changes.</summary>
    public static TextBlock Announced(string brush = "Soft")
    {
        TextBlock t = Text("", brush);
        AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
        return t;
    }

    public static T At<T>(this T element, int row, int column) where T : UIElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        return element;
    }

    public static T Named<T>(this T element, string name) where T : DependencyObject
    {
        AutomationProperties.SetName(element, name);
        return element;
    }

    public static T Margin<T>(this T element, double left, double top, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, right, bottom);
        return element;
    }
}

/// <summary>An entry in a drop-down list.</summary>
sealed record Choice<T>(string Text, T Value)
{
    public override string ToString() => Text;
}
