using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using WinSense.Core;
using WinSense.Core.Logging;

namespace WinSense.App.Pages;

sealed class LogsPage : UserControl, IPage
{
    /// <summary>What one line shows.</summary>
    internal sealed record Line(LogEntry Entry)
    {
        public string Time => Entry.LastOrTime is var t && t.Date == DateTime.Today ? $"Today {t:HH:mm:ss}" : $"{t:d MMM HH:mm:ss}";
        public string Level => Entry.Level.ToString();
        public string Message => Entry.Count > 1 ? $"{Entry.Message} ({Entry.Count} times)" : Entry.Message;
        public override string ToString() => $"{Time}, {Level}, {Message}"; // read out by screen readers
    }

    static readonly Choice<LogLevel>[] Filters =
        [new("Everything", LogLevel.Info), new("Warnings and errors", LogLevel.Warning), new("Errors only", LogLevel.Error)];

    readonly AppModel model;
    readonly string folder;
    readonly ComboBox filter = new ComboBox { ItemsSource = Filters, SelectedIndex = 0, Width = 180 }.Named("Show");
    readonly ListBox list = new ListBox
    {
        SelectionMode = SelectionMode.Extended, Background = null, BorderThickness = new Thickness(0), Padding = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    }.Named("Log, newest first");
    readonly TextBlock message = Ui.Announced(), empty = Ui.Text("", "Soft");
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    (DateTime, long) seen;
    List<LogEntry> entries = [];
    bool reading;

    public LogsPage(AppModel model, string? logFolder)
    {
        this.model = model;
        folder = logFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinSenseController");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
        list.ItemTemplate = LineTemplate();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Ui.Button("Copy", Copy));
        buttons.Children.Add(Ui.Button("Open folder", OpenFolder).Margin(8, 0));
        buttons.Children.Add(Ui.Button("Export report", async () => await ExportAsync()).Margin(8, 0));
        filter.HorizontalAlignment = HorizontalAlignment.Left;
        var bar = new Grid();
        bar.Children.Add(filter);
        bar.Children.Add(buttons);

        var layout = new DockPanel { Margin = new Thickness(28, 24, 20, 14) };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(message, Dock.Bottom);
        layout.Children.Add(bar);
        layout.Children.Add(message.Margin(0, 8));
        var body = new Grid();
        body.Children.Add(empty);
        body.Children.Add(list);
        layout.Children.Add(body.Margin(0, 16));
        Content = layout;

        filter.SelectionChanged += (_, _) => Fill();
        timer.Tick += async (_, _) => await ReadAsync();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => Copy()));
    }

    public void SetShown(bool shown)
    {
        timer.IsEnabled = shown;
        message.Text = "";
        if (shown) _ = ReadAsync();
    }

    static DataTemplate LineTemplate()
    {
        var grid = new FrameworkElementFactory(typeof(DockPanel));
        grid.AppendChild(Cell("Time", 122, "Soft"));
        FrameworkElementFactory level = Cell("Level", 68, "Soft");
        var colour = new Style(typeof(TextBlock));
        colour.Setters.Add(Painted("Soft"));
        foreach (var (name, brush) in new[] { ("Warning", "Attention"), ("Error", "Bad") })
            colour.Triggers.Add(new DataTrigger { Binding = new Binding("Level"), Value = name, Setters = { Painted(brush) } });
        colour.Triggers.Add(Selected());
        level.SetValue(StyleProperty, colour);
        grid.AppendChild(level);
        grid.AppendChild(Cell("Message", null, "Ink"));
        return new DataTemplate { VisualTree = grid };

        static Setter Painted(string brush) => new(TextBlock.ForegroundProperty, new DynamicResourceExtension(brush));
        // A contrast theme only promises that one colour can be read on its colour for what is selected.
        static DataTrigger Selected() => new()
        {
            Binding = new Binding("IsSelected") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1) }, Value = true, Setters = { Painted("OnChosen") },
        };
        static FrameworkElementFactory Cell(string path, double? width, string brush)
        {
            var cell = new FrameworkElementFactory(typeof(TextBlock));
            cell.SetBinding(TextBlock.TextProperty, new Binding(path) { Mode = BindingMode.OneWay });
            cell.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            if (path != "Level") cell.SetValue(StyleProperty, new Style(typeof(TextBlock)) { Setters = { Painted(brush) }, Triggers = { Selected() } });
            if (width is { } w) cell.SetValue(WidthProperty, w);
            return cell;
        }
    }

    async Task ReadAsync()
    {
        if (reading) return;
        reading = true;
        try
        {
            var file = new FileInfo(Path.Combine(folder, RollingLog.FileName));
            (DateTime, long) now = file.Exists ? (file.LastWriteTimeUtc, file.Length) : default;
            if (now == seen && entries.Count > 0) return;
            seen = now;
            entries = await Task.Run(() => RollingLog.ReadAll(folder));
            Fill();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { message.Text = "The log can't be read right now."; }
        finally { reading = false; }
    }

    void Fill()
    {
        LogLevel lowest = ((Choice<LogLevel>)filter.SelectedItem).Value;
        list.ItemsSource = entries.Where(e => e.Level >= lowest).Reverse().Select(e => new Line(e)).ToList();
        empty.Text = list.Items.Count > 0 ? "" : entries.Count == 0 ? "Nothing has been logged yet." : "Nothing to show. Choose Everything to see the rest.";
    }

    void Copy()
    {
        var lines = list.SelectedItems.Count > 0 ? list.Items.Cast<Line>().Where(list.SelectedItems.Contains) : list.Items.Cast<Line>();
        string[] text = [.. lines.Select(l => l.Entry.Format())];
        if (text.Length == 0) return;
        try
        {
            Clipboard.SetDataObject(string.Join(Environment.NewLine, text), copy: true);
            message.Text = text.Length == 1 ? "Copied 1 line." : $"Copied {text.Length} lines.";
        }
        catch (COMException) { message.Text = "Another program is using the clipboard. Try again."; }
    }

    void OpenFolder()
    {
        if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        else message.Text = "The folder doesn't exist yet, because nothing has been logged.";
    }

    async Task ExportAsync()
    {
        var dialog = new SaveFileDialog { FileName = $"WinSenseController report {DateTime.Now:yyyy-MM-dd HHmm}.txt", Filter = "Text file|*.txt", DefaultExt = ".txt" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            StatusText status = StatusText.For(model.Status);
            var report = await Task.Run(() => PcFacts.Report(model.Status, status.Sentence, RollingLog.ReadAll(folder)));
            await File.WriteAllTextAsync(dialog.FileName, report);
            message.Text = "Report saved. It has no usernames, controller addresses or button presses.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { message.Text = "The report couldn't be saved there. Choose another folder."; }
    }
}
