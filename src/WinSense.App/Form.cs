using System.Windows;
using System.Windows.Controls;

namespace WinSense.App;

/// <summary>Builds rows that show one part of the settings and change it.</summary>
/// <param name="edit">Makes a change. Never called while the rows are being filled.</param>
sealed class Form<T>(StackPanel into, Action<Func<T, T>> edit)
{
    /// <summary>Where the next rows go.</summary>
    public StackPanel Into { get; set; } = into;
    readonly List<Action<T>> fillers = [];

    public bool Filling { get; private set; }
    /// <summary>How wide the controls on the right are.</summary>
    public double ControlWidth { get; init; } = 240;

    public void Fill(T value)
    {
        bool before = Filling;
        Filling = true;
        foreach (var fill in fillers) fill(value);
        Filling = before;
    }

    public void OnFill(Action<T> fill) => fillers.Add(fill);

    public void Edit(Func<T, T> change)
    {
        if (!Filling) edit(change);
    }

    public TextBlock Section(string name, bool first = false)
    {
        TextBlock heading = Ui.Heading(name).Margin(0, first ? 0 : 28, 0, 8);
        Into.Children.Add(heading);
        return heading;
    }

    public TextBlock Note(string text)
    {
        TextBlock note = Ui.Text(text, "Soft").Margin(0, 1, 0, 6);
        Into.Children.Add(note);
        return note;
    }

    public FrameworkElement Line(string label, UIElement control)
    {
        TextBlock text = Ui.Text(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { MinHeight = 38 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ControlWidth) });
        row.Children.Add(text.Margin(0, 0, 12));
        row.Children.Add(control.At(0, 1));
        Into.Children.Add(row);
        return row;
    }

    public FrameworkElement Percent(string label, Func<T, int> get, Func<T, int, T> set, int max, int min = 0) => Line(label, Slider(label, get, set, max, min));

    /// <summary>Only the slider with its value, to put anywhere.</summary>
    public FrameworkElement Slider(string name, Func<T, int> get, Func<T, int, T> set, int max, int min = 0, Action<int>? shown = null)
    {
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center }.Named(name);
        TextBlock value = Ui.Text("0%");
        (value.Width, value.TextAlignment, value.VerticalAlignment, value.TextWrapping) = (44, TextAlignment.Right, VerticalAlignment.Center, TextWrapping.NoWrap);
        void Show(int v)
        {
            value.Text = $"{v}%";
            shown?.Invoke(v);
        }
        slider.ValueChanged += (_, e) =>
        {
            Show((int)e.NewValue);
            Edit(s => set(s, (int)e.NewValue));
        };
        fillers.Add(s =>
        {
            slider.Value = get(s);
            Show(get(s));
        });
        var both = new DockPanel();
        DockPanel.SetDock(value, Dock.Right);
        both.Children.Add(value);
        both.Children.Add(slider);
        return both;
    }

    public CheckBox Check(string label, Func<T, bool> get, Func<T, bool, T> set, string? name = null, Panel? inside = null)
    {
        var box = new CheckBox { Content = Ui.Text(label) }.Named(name ?? label).Margin(0, 5, 0, 5);
        box.Click += (_, _) => Edit(s => set(s, box.IsChecked == true));
        fillers.Add(s => box.IsChecked = get(s));
        (inside ?? Into).Children.Add(box);
        return box;
    }

    public void List<V>(string label, Func<T, V> get, Func<T, V, T> set, Func<T, Choice<V>[]> choices) => Line(label, Choose(label, get, set, choices));

    /// <summary>Only the drop-down list, to put anywhere.</summary>
    public ComboBox Choose<V>(string name, Func<T, V> get, Func<T, V, T> set, Func<T, Choice<V>[]> choices)
    {
        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center }.Named(name);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is Choice<V> c) Edit(s => set(s, c.Value)); };
        fillers.Add(s =>
        {
            Choice<V>[] all = choices(s);
            if (box.ItemsSource is not Choice<V>[] old || !old.SequenceEqual(all)) box.ItemsSource = all; // or an open list would close
            box.SelectedItem = all.First(c => Equals(c.Value, get(s)));
        });
        return box;
    }
}
