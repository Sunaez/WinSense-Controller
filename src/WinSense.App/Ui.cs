using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinSense.App;

/// <summary>Short ways to build the few kinds of element the pages use.</summary>
static class Ui
{
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>Gives something a brush of the theme, and the new one when the theme changes.</summary>
    public static T Painted<T>(this T element, DependencyProperty property, string brush) where T : FrameworkElement
    {
        element.SetResourceReference(property, brush);
        return element;
    }

    public static Border Box(this Border border, string? back, string line) =>
        (back is null ? border : border.Painted(Border.BackgroundProperty, back)).Painted(Border.BorderBrushProperty, line);

    public static TextBlock Text(string text, string brush = "Ink", double size = 14) =>
        new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }.Painted(TextBlock.ForegroundProperty, brush);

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
        var t = new LiveText { TextWrapping = TextWrapping.Wrap, FontSize = 14 }.Painted(TextBlock.ForegroundProperty, brush);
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

/// <summary>WPF only marks a text as one to read out. The screen reader has to be told about each change.</summary>
sealed class LiveText : TextBlock
{
    static LiveText() => TextProperty.OverrideMetadata(typeof(LiveText), new FrameworkPropertyMetadata("", (element, _) => ((LiveText)element).Changed()));

    void Changed()
    {
        // A little later, because the text often comes just before the part of the window it is in.
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) Dispatcher.BeginInvoke(Announce, DispatcherPriority.Background);
    }

    void Announce()
    {
        if (Text.Length > 0 && IsVisible && AutomationProperties.GetLiveSetting(this) != AutomationLiveSetting.Off)
            UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

/// <summary>Something that draws itself with the brushes of the theme, and again when they change.</summary>
abstract class Drawn : FrameworkElement
{
    static readonly DependencyProperty InkProperty =
        DependencyProperty.Register("Ink", typeof(Brush), typeof(Drawn), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected Drawn() => SetResourceReference(InkProperty, "Ink");
}

/// <summary>An entry in a drop-down list.</summary>
sealed record Choice<T>(string Text, T Value)
{
    public override string ToString() => Text;
}
