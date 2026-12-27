using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using WinSense.Core.Config;

namespace WinSense.App.Pages;

/// <summary>What concerns the PC rather than one controller.</summary>
sealed class SettingsPage : UserControl, IPage
{
    readonly AppModel model;
    readonly TextBlock stopped = Ui.Text("The background service isn't running, so settings can't be changed.", "Soft");
    readonly StackPanel rows = new();
    readonly Form<Settings> form;

    public SettingsPage(AppModel model)
    {
        this.model = model;
        form = new Form<Settings>(rows, model.Edit);

        form.Section("When the PC turns on", first: true);
        form.Check("Work immediately, even at the lock screen", s => s.WorkBeforeSignIn, (s, v) => s with { WorkBeforeSignIn = v });
        form.Note("If this is off, you need a keyboard to enter your PIN after a restart.");
        form.Check("Use the standard buttons at the lock screen", s => s.StandardLayoutWhenLocked, (s, v) => s with { StandardLayoutWhenLocked = v });
        form.Note("So a changed button, stick or trigger can't lock you out.");

        form.Section("Several controllers");
        form.Check("Show each controller's number on its lights", s => s.ShowNumbers, (s, v) => s with { ShowNumbers = v });
        form.Note("A DualShock 4 shows blue, red, green or pink instead, unless you chose a colour for it.");

        form.Section("Battery in other apps");
        form.Check("Tell Windows the battery level", s => s.ReportBattery, (s, v) => s with { ReportBattery = v });
        form.Note("Apps such as BatteryHub can then show it, in steps of 10%.");
        form.Check("Share controllers with other apps", s => s.ShareController, (s, v) => s with { ShareController = v });
        form.Note("Only if a battery app still doesn't show one, most likely on a cable. Games may then see two controllers, unless HidHide hides the real one.");

        form.Section("Tray icon and notifications");
        form.Check("Open the tray icon when I sign in", s => s.OpenTrayAtSignIn, (s, v) => s with { OpenTrayAtSignIn = v });
        form.Check("Tell me when a controller connects", s => s.NotifyConnected, (s, v) => s with { NotifyConnected = v });
        form.Check("Tell me when a battery is low", s => s.NotifyLowBattery, (s, v) => s with { NotifyLowBattery = v });
        form.Check("Tell me when there's a problem", s => s.NotifyProblem, (s, v) => s with { NotifyProblem = v });

        form.Section("Games to warn about");
        form.Note("Some games don't allow virtual controllers. You get a warning if one of these starts while this is on.");
        Games();

        form.Section("Back up your settings");
        form.Note("Saves everything on this page and for every controller in a file, for example to use it on another PC. Your controllers' names and the games above are in it too.");
        Backup();

        var all = new StackPanel { Margin = new Thickness(24, 20, 24, 24), MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        all.Children.Add(stopped);
        all.Children.Add(rows);
        Content = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        model.SettingsLoaded += Fill;
        model.StatusChanged += Enable;
        Fill();
    }

    public void SetShown(bool shown)
    {
        if (shown) Fill();
    }

    void Fill()
    {
        if (model.Settings is { } s) form.Fill(s);
        Enable();
    }

    void Enable()
    {
        rows.Visibility = model.Settings is null ? Visibility.Collapsed : Visibility.Visible;
        stopped.Visibility = model.Known && model.Settings is null ? Visibility.Visible : Visibility.Collapsed;
    }

    // --- Backup ---

    readonly TextBlock backupResult = Ui.Announced();
    readonly Button undo = Ui.Button("Undo the import", () => { });
    Settings? before; // what the last import replaced, until something else is changed
    bool replacing;

    void Backup()
    {
        var buttons = new WrapPanel();
        buttons.Children.Add(Ui.Button("Export settings", ChooseExport).Margin(0, 4, 8, 4));
        buttons.Children.Add(Ui.Button("Import settings", ChooseImport).Margin(0, 4, 8, 4));
        buttons.Children.Add(undo.Margin(0, 4, 0, 4));
        undo.Click += (_, _) =>
        {
            if (before is not { } old) return;
            Replace(old);
            Tell("Your settings are as they were before the import.");
        };
        rows.Children.Add(buttons);
        rows.Children.Add(backupResult.Margin(0, 6));
        Tell("");
        model.SettingsEdited += () => { if (!replacing) Tell(""); };
        model.SettingsSaved += why => { if (why is not null) Tell(""); }; // the top of the window says so
    }

    void Tell(string text, Settings? old = null)
    {
        before = old;
        undo.Visibility = old is null ? Visibility.Collapsed : Visibility.Visible;
        backupResult.Text = text;
    }

    void Replace(Settings settings)
    {
        replacing = true;
        model.Replace(settings);
        replacing = false;
    }

    const string FileType = "WinSenseController settings|*.json";

    void ChooseExport()
    {
        var dialog = new SaveFileDialog { FileName = $"WinSenseController settings {DateTime.Now:yyyy-MM-dd}.json", Filter = FileType, DefaultExt = ".json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Export(dialog.FileName);
    }

    void ChooseImport()
    {
        var dialog = new OpenFileDialog { Filter = FileType + "|All files|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Import(dialog.FileName);
    }

    internal void Export(string path)
    {
        if (model.Settings is not { } s) return;
        try
        {
            File.WriteAllBytes(path, SettingsFile.Write(s));
            Tell("Settings exported.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Tell("The settings couldn't be saved there. Choose another folder."); }
    }

    internal void Import(string path)
    {
        if (model.Settings is not { } old) return;
        try
        {
            if (new FileInfo(path).Length > SettingsFile.MaxSize)
            {
                Tell("The file is far too large to be one with settings.");
                return;
            }
            if (SettingsFile.Read(File.ReadAllBytes(path), out List<string> problems) is not { } read)
            {
                Tell(problems[0]);
                return;
            }
            Replace(read with { Enabled = old.Enabled });
            Tell(problems.Count switch
            {
                0 => "Settings imported.",
                1 => "Settings imported. One value in the file couldn't be used, so that one is back to normal.",
                int n => $"Settings imported. {n} values in the file couldn't be used, so those are back to normal.",
            }, old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Tell("The file couldn't be read."); }
    }

    // --- Games ---

    void Games()
    {
        var name = new TextBox { MaxLength = SettingsValidator.MaxGameLength, Width = 240 }.Named("Program name of the game");
        TextBlock wrong = Ui.Announced("Attention");
        var list = new StackPanel();
        Button add = Ui.Button("Add game", Add);
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };

        var entry = new StackPanel { Orientation = Orientation.Horizontal };
        entry.Children.Add(name);
        entry.Children.Add(add.Margin(8, 0));
        rows.Children.Add(Ui.Text("Program name, such as game.exe").Margin(0, 6, 0, 6));
        rows.Children.Add(entry);
        rows.Children.Add(wrong.Margin(0, 6));
        rows.Children.Add(list.Margin(0, 6));
        form.OnFill(s => Show(s.WarnGames));

        void Add()
        {
            string game = name.Text.Trim();
            if (game.Length > 0 && !game.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) game += ".exe";
            string[] games = model.Settings?.WarnGames ?? [];
            wrong.Text = game.Length == 0 ? "Type the game's program name first."
                : game.Length > SettingsValidator.MaxGameLength ? "That name is too long."
                : game.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Use only the program name, without a folder."
                : games.Contains(game, StringComparer.OrdinalIgnoreCase) ? $"{game} is already in the list."
                : games.Length >= SettingsValidator.MaxGames ? $"The list can hold {SettingsValidator.MaxGames} games."
                : "";
            if (wrong.Text.Length > 0) return;
            name.Text = "";
            Change([.. games, game]);
        }
        void Change(string[] games)
        {
            form.Edit(s => s with { WarnGames = games });
            Show(games);
        }
        void Show(string[] games)
        {
            list.Children.Clear();
            foreach (string game in games)
            {
                var row = new DockPanel { MaxWidth = 338, HorizontalAlignment = HorizontalAlignment.Left, Width = 338 };
                Button remove = Ui.Button("Remove", () => { Change([.. model.Settings!.WarnGames.Where(g => g != game)]); name.Focus(); }).Named($"Remove {game}");
                DockPanel.SetDock(remove, Dock.Right);
                TextBlock text = Ui.Text(game);
                (text.VerticalAlignment, text.TextWrapping, text.TextTrimming, text.ToolTip) = (VerticalAlignment.Center, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, game);
                row.Children.Add(remove);
                row.Children.Add(text.Margin(0, 0, 8));
                list.Children.Add(row.Margin(0, 4));
            }
        }
    }
}
