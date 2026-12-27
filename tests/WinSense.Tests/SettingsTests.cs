using WinSense.Core.Ipc;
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
        var buttons = PadSettings.StandardButtons();
        buttons[PadButton.Cross] = XboxButton.B;
        buttons[PadButton.Mic] = XboxButton.Xbox;
        buttons[PadButton.BackLeft] = XboxButton.LeftTrigger;
        buttons[PadButton.R2] = XboxButton.RightBumper;
        var saved = new Settings
        {
            Enabled = false, LeftStickDeadZone = 1, RightStickDeadZone = 2, LeftTriggerDeadZone = 3, RightTriggerDeadZone = 4,
            RumbleStrength = 55, Buttons = buttons, LightBar = new LightBar { Change = true, Red = 1, Green = 2, Blue = 3, Brightness = 40 },
            BluetoothIdleMinutes = 15, StandardLayoutWhenLocked = false, OpenTrayAtSignIn = false,
            NotifyConnected = true, NotifyLowBattery = true, NotifyProblem = false, WarnGames = ["game.exe", "Other Game.exe"], Turbo = false,
            Controllers = new() { ["0123456789abcdef"] = new PadSettings { Name = "Zoë's 🎮", LeftStickDeadZone = 5, TriggerFullPress = 50, RumbleStrength = 20, SwapSticks = true, LeftStickCircular = true, Buttons = buttons, BluetoothIdleMinutes = 5 } },
        };
        var store = new SettingsStore(folder.Path);
        store.Save(new Settings()); // saving over an existing file
        store.Save(saved);
        Settings loaded = store.Load(out var problems);

        Assert.Empty(problems);
        Assert.Equal(saved.Buttons, loaded.Buttons);
        Assert.Equal(saved.WarnGames, loaded.WarnGames);
        var (key, own) = Assert.Single(loaded.Controllers);
        Assert.Equal(buttons, own.Buttons);
        Assert.Equal(saved.Controllers[key] with { Buttons = own.Buttons }, own);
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
    public void Each_controller_has_its_own_settings_and_new_ones_start_with_the_shared_ones()
    {
        string mine = PadKey.For(0xA1B2C3D4E5F6)!;
        Settings s = new() { LeftStickDeadZone = 7, WorkBeforeSignIn = false };
        Assert.Same(s, s.For(mine));
        s = s.With(mine, p => (p with { TriggerFullPress = 40, RumbleStrength = 10 }).WithButton(PadButton.Cross, XboxButton.B));
        Assert.Equal((7, 40, 10, XboxButton.B), (s.For(mine).LeftStickDeadZone, s.For(mine).TriggerFullPress, s.For(mine).RumbleStrength, s.For(mine).Buttons[PadButton.Cross]));
        Assert.Equal((7, 100, 100, XboxButton.A), (s.LeftStickDeadZone, s.TriggerFullPress, s.For("other").RumbleStrength, s.Buttons[PadButton.Cross]));
        Assert.False(s.For(mine) is Settings); // or the file would hold everything twice

        s = s.With(null, p => p with { LeftStickDeadZone = 20 });
        Assert.Equal((7, 20, false), (s.For(mine).LeftStickDeadZone, s.For(null).LeftStickDeadZone, s.WorkBeforeSignIn));
        var half = new PadState { RightTrigger = 110 };
        Assert.Equal((255, 110), (new InputProfile(s.For(mine)).Map(half).RightTrigger, new InputProfile(s.For(PadKey.For(5))).Map(half).RightTrigger));

        s = s.With(mine, p => p.Standard()).With(null, p => p.Standard());
        Assert.Equal(new PadSettings() with { Buttons = s.For(mine).Buttons }, s.For(mine));
        Assert.Equal(PadSettings.StandardButtons(), s.For(mine).Buttons);
        Assert.Equal((0, false), (s.LeftStickDeadZone, s.WorkBeforeSignIn));
    }

    [Fact]
    public void A_new_controller_beyond_the_most_that_are_kept_replaces_the_oldest_and_still_fits_in_one_message()
    {
        Settings s = new();
        // With the longest names, in letters that take the most room.
        string name = new('\u4E2D', SettingsValidator.MaxNameLength);
        for (uint i = 1; i <= Settings.MaxControllers + 1; i++) s = s.With(PadKey.For(i), p => p with { Name = name, LightBar = new LightBar { Change = true, Red = 255, Green = 255 } });
        Assert.Equal(Settings.MaxControllers, s.Controllers.Count);
        Assert.False(s.Controllers.ContainsKey(PadKey.For(1)!));
        Assert.True(s.Controllers.ContainsKey(PadKey.For(Settings.MaxControllers + 1)!));
        s = s with { WarnGames = [.. Enumerable.Range(0, 100).Select(i => new string('x', 90) + i)] };
        Assert.InRange(Protocol.Encode(new Request { Type = RequestType.SetSettings, Settings = s }).Length, 1, Protocol.MaxMessage);
    }

    [Fact]
    public void Controllers_set_up_with_0_5_0_keep_what_they_did()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("settings.json"), """
            { "version": 1, "leftStickDeadZone": 3, "swapSticks": true, "rumbleStrength": 42, "turbo": false, "bluetoothIdleMinutes": 15, "buttons": { "Cross": "B" },
              "lightBar": { "change": true, "red": 9, "green": 8, "blue": 7, "brightness": 50 },
              "controllers": { "0123456789abcdef": { "leftStickDeadZone": 12, "rightStickDeadZone": 0, "leftTriggerDeadZone": 0, "rightTriggerDeadZone": 4, "triggerFullPress": 60 } } }
            """);
        var store = new SettingsStore(folder.Path);
        Settings s = store.Load(out List<string> problems);
        Assert.Empty(problems);
        PadSettings own = s.Controllers["0123456789abcdef"];
        Assert.Equal((12, 4, 60), (own.LeftStickDeadZone, own.RightTriggerDeadZone, own.TriggerFullPress));
        Assert.Equal((true, 42, false, 15, XboxButton.B), (own.SwapSticks, own.RumbleStrength, own.Turbo, own.BluetoothIdleMinutes, own.Buttons[PadButton.Cross]));
        Assert.Equal(new LightBar { Change = true, Red = 9, Green = 8, Blue = 7, Brightness = 50 }, own.LightBar);

        // Once saved, it isn't filled in from the shared ones a second time.
        store.Save(s.With("0123456789abcdef", p => p with { RumbleStrength = 100, SwapSticks = false }));
        own = store.Load(out _).Controllers["0123456789abcdef"];
        Assert.Equal((100, false, 12), (own.RumbleStrength, own.SwapSticks, own.LeftStickDeadZone));
    }

    [Fact]
    public void Bad_controller_entries_are_dropped_and_bad_values_reset()
    {
        var problems = new List<string>();
        Settings s = SettingsValidator.Clean(new Settings { Controllers = new()
        {
            ["../../evil"] = new(), ["0123456789abcdef"] = new() { LeftStickDeadZone = 99, RightStickDeadZone = 9, RumbleStrength = 300, LightBar = null!, Buttons = null! }, ["1123456789abcdef"] = null!,
        } }, problems);
        Assert.True(problems.Count >= 5, string.Join("\n", problems));
        PadSettings kept = s.Controllers.Single().Value;
        Assert.Equal((0, 9, 100, new LightBar()), (kept.LeftStickDeadZone, kept.RightStickDeadZone, kept.RumbleStrength, kept.LightBar));
        new InputProfile(kept); // would throw if the buttons were unusable

        problems.Clear();
        s = SettingsValidator.Clean(new Settings { Controllers = Enumerable.Range(1, 60).ToDictionary(i => PadKey.For((ulong)i)!, _ => new PadSettings()) }, problems);
        Assert.Equal((Settings.MaxControllers, 1), (s.Controllers.Count, problems.Count));
    }

    [Fact]
    public void Settings_from_0_7_0_get_the_new_buttons_and_no_name()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("settings.json"), """
            { "version": 2, "buttons": { "Cross": "B", "Mic": "Y" }, "controllers": { "0123456789abcdef": { "rumbleStrength": 30, "buttons": { "Circle": "A" } } } }
            """);
        Settings s = new SettingsStore(folder.Path).Load(out List<string> problems);
        Assert.Empty(problems);
        PadSettings own = s.For("0123456789abcdef");
        Assert.Equal((XboxButton.B, XboxButton.Y, 30, XboxButton.A), (s.Buttons[PadButton.Cross], s.Buttons[PadButton.Mic], own.RumbleStrength, own.Buttons[PadButton.Circle]));
        foreach (PadSettings p in new[] { s, own })
        {
            Assert.Equal(PadState.ButtonCount, p.Buttons.Count);
            Assert.Equal((XboxButton.None, XboxButton.LeftTrigger, XboxButton.RightTrigger, ""), (p.Buttons[PadButton.BackLeft], p.Buttons[PadButton.L2], p.Buttons[PadButton.R2], p.Name));
        }
        Assert.Null(s.NameOf("0123456789abcdef"));
    }

    [Fact]
    public void A_name_belongs_to_one_controller_and_survives_a_reset()
    {
        string mine = PadKey.For(1)!, other = PadKey.For(2)!;
        Settings s = new Settings().With(mine, p => p with { Name = "Couch", RumbleStrength = 5 });
        Assert.Equal(("Couch", null, null), (s.NameOf(mine), s.NameOf(other), s.NameOf(null)));
        s = s.With(mine, p => p.Standard()).With(other, p => p with { RumbleStrength = 6 });
        Assert.Equal(("Couch", 100, null), (s.NameOf(mine), s.For(mine).RumbleStrength, s.NameOf(other)));

        // Not for controllers that connect for the first time, or they would all have it.
        Assert.Equal("", SettingsValidator.Clean(new Settings { Name = "Everyone" }, []).Name);
    }

    [Theory]
    [InlineData("  Couch  ", "Couch", 0), InlineData("", "", 0), InlineData("a\nb", "", 1), InlineData("1234567890123456789012345678901", "", 1), InlineData(null, "", 0)]
    public void Names_are_short_and_on_one_line(string? name, string kept, int problemCount)
    {
        var problems = new List<string>();
        Settings s = SettingsValidator.Clean(new Settings { Controllers = new() { [PadKey.For(1)!] = new PadSettings { Name = name! } } }, problems);
        Assert.Equal((kept, problemCount), (s.For(PadKey.For(1)).Name, problems.Count));
    }

    [Fact]
    public void An_exported_file_brings_everything_back_except_whether_it_is_on()
    {
        string key = PadKey.For(7)!;
        Settings mine = new Settings { Enabled = false, ShareController = true, WarnGames = ["game.exe"], LeftStickDeadZone = 9 }
            .With(key, p => (p with { Name = "Desk", TriggerFullPress = 30 }).WithButton(PadButton.BackRight, XboxButton.RightTrigger));
        byte[] file = SettingsFile.Write(mine);
        Settings back = SettingsFile.Read(file, out List<string> problems)!;
        Assert.Empty(problems);
        Assert.Equal(["game.exe"], back.WarnGames);
        Assert.Equal((true, true, 9, "Desk", 30, XboxButton.RightTrigger),
            (back.Enabled, back.ShareController, back.LeftStickDeadZone, back.NameOf(key), back.For(key).TriggerFullPress, back.For(key).Buttons[PadButton.BackRight]));
        Assert.Equal(file, SettingsFile.Write(back));

        // The service's own file is the same kind, with or without the mark some editors add.
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.Path);
        store.Save(mine);
        Assert.Equal(file, SettingsFile.Write(SettingsFile.Read(File.ReadAllBytes(store.FilePath), out _)!));
        Assert.NotNull(SettingsFile.Read([0xEF, 0xBB, 0xBF, .. file], out _));
    }

    [Theory]
    [InlineData(""), InlineData("null"), InlineData("[]"), InlineData("{}"), InlineData("{"), InlineData("hello"), InlineData("7")]
    [InlineData("""{ "name": "some-package", "version": "1.2.3", "buttons": {} }"""), InlineData("""{ "version": 2 }"""), InlineData("""{ "version": 2, "buttons": 5 }""")]
    [InlineData("""{ "version": 99999999999, "buttons": {} }"""), InlineData("""{ "version": 2, "buttons": { "Cross": "Nonsense" } }""")]
    public void A_file_that_is_something_else_is_refused_instead_of_resetting_everything(string text)
    {
        Assert.Null(SettingsFile.Read(Encoding.UTF8.GetBytes(text), out List<string> problems));
        Assert.Contains("isn't a file with settings", Assert.Single(problems));
    }

    [Fact]
    public void A_newer_or_huge_file_is_refused_and_bad_values_are_repaired()
    {
        Assert.Null(SettingsFile.Read(Encoding.UTF8.GetBytes($$"""{ "version": {{Settings.CurrentVersion + 1}}, "buttons": {} }"""), out List<string> problems));
        Assert.Contains("newer version", Assert.Single(problems));
        Assert.Null(SettingsFile.Read(new byte[SettingsFile.MaxSize + 1], out problems));
        Assert.Contains("too large", Assert.Single(problems));
        Settings s = SettingsFile.Read("""{ "version": 2, "buttons": {}, "rumbleStrength": 900, "leftStickDeadZone": 8 }"""u8, out problems)!;
        Assert.Equal((100, 8, 1), (s.RumbleStrength, s.LeftStickDeadZone, problems.Count));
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
