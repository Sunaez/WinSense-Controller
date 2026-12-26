using System.Text;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class SettingsTests
{
    [Fact]
    public void Defaults_are_the_ones_in_the_specification()
    {
        var s = new Settings();
        Assert.True(s.Enabled);
        Assert.Equal((0, 0, 0, 0, 100), (s.LeftStickDeadZone, s.RightStickDeadZone, s.LeftTriggerDeadZone, s.RightTriggerDeadZone, s.RumbleStrength));
        Assert.Equal(XboxButton.View, s.Buttons[PadButton.Touchpad]);
        Assert.Equal(XboxButton.None, s.Buttons[PadButton.Mic]);
        Assert.Equal(PadState.ButtonCount, s.Buttons.Count);
        Assert.False(s.LightBar.Change);
        Assert.Equal(0, s.BluetoothIdleMinutes);
        Assert.True(s.StandardLayoutWhenLocked);
        Assert.True(s.OpenTrayAtSignIn);
        Assert.Equal((false, false, true), (s.NotifyConnected, s.NotifyLowBattery, s.NotifyProblem));
        Assert.Empty(s.WarnGames);
    }

    [Fact]
    public void A_missing_file_gives_the_defaults_without_complaint()
    {
        using var folder = new TempFolder();
        Settings s = new SettingsStore(folder.Path).Load(out var problems);
        Assert.Empty(problems);
        Assert.True(s.Enabled);
    }

    [Fact]
    public void Everything_survives_saving_and_loading()
    {
        using var folder = new TempFolder();
        var buttons = Settings.StandardButtons();
        buttons[PadButton.Cross] = XboxButton.B;
        buttons[PadButton.Mic] = XboxButton.Xbox;
        var saved = new Settings
        {
            Enabled = false, LeftStickDeadZone = 1, RightStickDeadZone = 2, LeftTriggerDeadZone = 3, RightTriggerDeadZone = 4,
            RumbleStrength = 55, Buttons = buttons, LightBar = new LightBar { Change = true, Red = 1, Green = 2, Blue = 3, Brightness = 40 },
            BluetoothIdleMinutes = 15, StandardLayoutWhenLocked = false, OpenTrayAtSignIn = false,
            NotifyConnected = true, NotifyLowBattery = true, NotifyProblem = false, WarnGames = ["game.exe", "Other Game.exe"], Turbo = false,
            Controllers = new() { ["0123456789abcdef"] = new PadTuning { LeftStickDeadZone = 5, TriggerFullPress = 50 } },
        };
        var store = new SettingsStore(folder.Path);
        store.Save(new Settings()); // saving over an existing file
        store.Save(saved);
        Settings loaded = store.Load(out var problems);

        Assert.Empty(problems);
        Assert.Equal(saved.Buttons, loaded.Buttons);
        Assert.Equal(saved.WarnGames, loaded.WarnGames);
        Assert.Equal(saved.Controllers, loaded.Controllers);
        Assert.Equal(saved with { Buttons = loaded.Buttons, WarnGames = loaded.WarnGames, Controllers = loaded.Controllers }, loaded);
        Assert.Equal(["settings.json"], Directory.GetFiles(folder.Path).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("not json at all")]
    [InlineData("{\"leftStickDeadZone\": \"abc\"}")]
    [InlineData("{\"leftStickDeadZone\": 99999999999999}")]
    [InlineData("{\"buttons\": {\"cross\": \"nonsense\"}}")]
    [InlineData("{\"buttons\": null}")]
    [InlineData("{\"lightBar\": {\"red\": 300}}")]
    [InlineData("{\"rumbleStrength\": 1, \"rumbleStrength\": 2}")]
    [InlineData("\0\0\0\0\0\0\0\0")]
    public void A_corrupt_file_gives_the_defaults_and_keeps_a_copy(string content)
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.Path);
        File.WriteAllText(store.FilePath, content);
        Settings s = store.Load(out var problems);

        Assert.NotEmpty(problems);
        Assert.Equal((0, 100, true), (s.LeftStickDeadZone, s.RumbleStrength, s.Enabled));
        Assert.Equal(XboxButton.A, s.Buttons[PadButton.Cross]);
        Assert.Equal(content, File.ReadAllText(folder.File("settings.bad.json")));
        store.Save(s);
        store.Load(out problems);
        Assert.Empty(problems);
    }

    [Fact]
    public void Random_damage_never_stops_loading()
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.Path);
        store.Save(new Settings { WarnGames = ["game.exe"] });
        byte[] good = File.ReadAllBytes(store.FilePath);
        var random = new Random(99);
        for (int i = 0; i < 500; i++)
        {
            byte[] bad = [.. good[..random.Next(good.Length)]];
            for (int n = 0; n < 5 && bad.Length > 0; n++) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            File.WriteAllBytes(store.FilePath, bad);
            new InputProfile(store.Load(out _)); // would throw if anything unusable came back
        }
    }

    [Fact]
    public void A_huge_file_is_not_read()
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.Path);
        File.WriteAllText(store.FilePath, new string(' ', 300_000));
        store.Load(out var problems);
        Assert.Contains("far too large", Assert.Single(problems));
    }

    [Fact]
    public void Problems_do_not_quote_the_file()
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.Path);
        File.WriteAllText(store.FilePath, "{\"warnGames\": secret-text}");
        store.Load(out var problems);
        Assert.DoesNotContain("secret", string.Concat(problems));
    }

    [Fact]
    public void Out_of_range_values_go_back_to_their_defaults_and_the_rest_is_kept()
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.Path);
        File.WriteAllText(store.FilePath, """
            {"version": 7, "somethingNew": true, "enabled": false, "leftStickDeadZone": 51, "rightStickDeadZone": 12, "leftTriggerDeadZone": -1,
             "rumbleStrength": 101, "bluetoothIdleMinutes": 1000000, "buttons": {"Cross": "B", "Circle": 77}, "warnGames": ["ok.exe", "C:\\bad.exe", "OK.EXE", ""]}
            """, Encoding.UTF8);
        Settings s = store.Load(out var problems);

        Assert.True(problems.Count == 7, string.Join("\n", problems));
        Assert.Equal((Settings.CurrentVersion, false, 0, 12, 0, 100, 0),
            (s.Version, s.Enabled, s.LeftStickDeadZone, s.RightStickDeadZone, s.LeftTriggerDeadZone, s.RumbleStrength, s.BluetoothIdleMinutes));
        Assert.Equal((XboxButton.B, XboxButton.B, XboxButton.Y), (s.Buttons[PadButton.Cross], s.Buttons[PadButton.Circle], s.Buttons[PadButton.Triangle]));
        Assert.Equal(["ok.exe"], s.WarnGames);
    }

    [Fact]
    public void Fields_missing_from_an_older_file_get_their_defaults()
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.Path);
        File.WriteAllText(store.FilePath, "{\"lightBar\": {}}");
        Settings s = store.Load(out var problems), d = new();
        Assert.Empty(problems);
        Assert.Equal(d.Buttons, s.Buttons);
        Assert.Empty(s.Controllers);
        Assert.Equal(d with { Buttons = s.Buttons, WarnGames = s.WarnGames, Controllers = s.Controllers }, s);
    }

    [Theory]
    [InlineData("..\\a.exe"), InlineData("a/b.exe"), InlineData("a:b"), InlineData(".."), InlineData("a\nb"), InlineData("  ")]
    public void Game_entries_must_be_plain_file_names(string name)
    {
        var problems = new List<string>();
        Assert.Empty(SettingsValidator.Clean(new Settings { WarnGames = [name] }, problems).WarnGames);
        Assert.Single(problems);
    }

    [Fact]
    public void Settings_from_0_3_0_are_kept_and_new_ones_get_their_defaults()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("settings.json"), """
            { "version": 1, "enabled": true, "leftStickDeadZone": 7, "triggerFullPress": 60, "swapSticks": true, "rumbleStrength": 42,
              "workBeforeSignIn": false, "buttons": { "Cross": "B", "Create": "Menu" }, "lightBar": { "change": true, "red": 9, "green": 8, "blue": 7, "brightness": 50 },
              "bluetoothIdleMinutes": 15, "notifyLowBattery": true, "warnGames": [ "game.exe" ] }
            """);
        Settings s = new SettingsStore(folder.Path).Load(out List<string> problems);
        Assert.Equal((7, 60, true, 42, false, 15, true), (s.LeftStickDeadZone, s.TriggerFullPress, s.SwapSticks, s.RumbleStrength, s.WorkBeforeSignIn, s.BluetoothIdleMinutes, s.NotifyLowBattery));
        Assert.Equal((XboxButton.B, XboxButton.Menu), (s.Buttons[PadButton.Cross], s.Buttons[PadButton.Create]));
        Assert.Equal(new LightBar { Change = true, Red = 9, Green = 8, Blue = 7, Brightness = 50 }, s.LightBar);
        Assert.Equal(["game.exe"], s.WarnGames);
        Assert.Equal((true, true, false, true), (s.ShowNumbers, s.ReportBattery, s.ShareController, s.Turbo));
    }

    [Fact]
    public void A_touchpad_choice_from_before_0_5_0_counts_for_both_sides()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("settings.json"), """{ "buttons": { "Touchpad": "A" } }""");
        Settings s = new SettingsStore(folder.Path).Load(out List<string> problems);
        Assert.Empty(problems);
        Assert.Equal((XboxButton.A, XboxButton.A), (s.Buttons[PadButton.TouchpadLeft], s.Buttons[PadButton.TouchpadRight]));
    }

    [Fact]
    public void Controllers_have_their_own_dead_zones_and_the_others_share_theirs()
    {
        string mine = PadKey.For(0xA1B2C3D4E5F6)!;
        Settings s = new Settings { LeftStickDeadZone = 7, SwapSticks = true };
        s = s.WithTuning(mine, s.TuningFor(mine) with { TriggerFullPress = 40 });
        Assert.Equal((7, 40), (s.TuningFor(mine).LeftStickDeadZone, s.TuningFor(mine).TriggerFullPress));
        Assert.Equal((7, 100), (s.TuningFor(null).LeftStickDeadZone, s.TuningFor("other").TriggerFullPress));
        s = s.WithTuning(null, s.TuningFor(null) with { LeftStickDeadZone = 20 });
        Assert.Equal((7, 20), (s.TuningFor(mine).LeftStickDeadZone, s.LeftStickDeadZone));
        var half = new PadState { RightTrigger = 110 };
        Assert.Equal((255, 110), (new InputProfile(s, mine).Map(half).RightTrigger, new InputProfile(s, PadKey.For(5)).Map(half).RightTrigger));
        Assert.Equal(20, s.WithoutTuning(mine).TuningFor(mine).LeftStickDeadZone);
    }

    [Fact]
    public void Bad_controller_entries_are_dropped_and_bad_values_reset()
    {
        var problems = new List<string>();
        Settings s = SettingsValidator.Clean(new Settings { Controllers = new()
        {
            ["../../evil"] = new(), ["0123456789abcdef"] = new() { LeftStickDeadZone = 99, RightStickDeadZone = 9 }, ["1123456789abcdef"] = null!,
        } }, problems);
        Assert.Equal(3, problems.Count);
        Assert.Equal((0, 9), (s.Controllers.Single().Value.LeftStickDeadZone, s.Controllers.Single().Value.RightStickDeadZone));

        problems.Clear();
        s = SettingsValidator.Clean(new Settings { Controllers = Enumerable.Range(1, 60).ToDictionary(i => PadKey.For((ulong)i)!, _ => new PadTuning()) }, problems);
        Assert.Equal((SettingsValidator.MaxOwnTunings, 1), (s.Controllers.Count, problems.Count));
    }

    [Fact]
    public void A_controller_key_does_not_show_the_address()
    {
        Assert.Null(PadKey.For(0));
        string key = PadKey.For(0xA1B2C3D4E5F6)!;
        Assert.True(PadKey.IsValid(key));
        Assert.Equal(key, PadKey.For(0xA1B2C3D4E5F6));
        Assert.DoesNotContain("a1b2c3", key);
        Assert.NotEqual(key, PadKey.For(0xA1B2C3D4E5F7));
    }
}
