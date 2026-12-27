using System.Windows.Threading;
using WinSense.Core.Config;
using WinSense.Core.Ipc;

namespace WinSense.App;

/// <summary>What the pages show. Used on the window's thread only.</summary>
sealed class AppModel
{
    const int SaveDelayMs = 400;
    static readonly TimeSpan Seen = TimeSpan.FromSeconds(1), Hidden = TimeSpan.FromSeconds(5);

    readonly IServiceClient client;
    readonly DispatcherTimer poll = new() { Interval = Seen };
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(SaveDelayMs) };
    bool refreshing, keepWatching, watching;

    public AppModel(IServiceClient client)
    {
        this.client = client;
        client.Input += input => save.Dispatcher.BeginInvoke(() => { if (watching) Input?.Invoke(input); });
        poll.Tick += async (_, _) => await RefreshAsync();
        save.Tick += async (_, _) => await SaveNowAsync();
    }

    /// <summary>False until the first answer or failure, so nothing wrong flashes up at the start.</summary>
    public bool Known { get; private set; }
    /// <summary>Null when the service isn't running.</summary>
    public StatusReport? Status { get; private set; }
    /// <summary>Null until the service has sent them.</summary>
    public Settings? Settings { get; private set { field = value; LastSettings = value ?? LastSettings; } }
    /// <summary>The latest known settings, for the tray while the service is away.</summary>
    public Settings? LastSettings { get; private set; }

    public event Action? StatusChanged;
    /// <summary>The settings came from the service, so the pages should show them again.</summary>
    public event Action? SettingsLoaded;
    /// <summary>The settings changed here, for pages that share a setting.</summary>
    public event Action? SettingsEdited;
    /// <summary>Null when saved, or the reason they weren't.</summary>
    public event Action<string?>? SettingsSaved;
    public event Action<LiveInput[]>? Input;

    /// <summary>For the tray icon: keep asking now and then while the window can't be seen.</summary>
    public void KeepWatching()
    {
        keepWatching = true;
        SetVisible(false);
        _ = RefreshAsync();
    }

    /// <summary>Asks every second while the window can be seen, and otherwise rarely or not at all.</summary>
    public void SetVisible(bool visible)
    {
        poll.Interval = visible ? Seen : Hidden;
        poll.IsEnabled = visible || keepWatching;
        if (visible) _ = RefreshAsync();
        else if (save.IsEnabled) _ = SaveNowAsync();
    }

    public async Task RefreshAsync()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            Status = (await client.AskAsync(new Request { Type = RequestType.GetStatus })).Status;
            if (Settings is null) await LoadSettingsAsync();
        }
        catch (Exception e) when (e is ServiceUnavailableException or ProtocolException)
        {
            Status = null;
            if (!save.IsEnabled) Settings = null; // read them again once it is back
        }
        finally { refreshing = false; }
        Known = true;
        StatusChanged?.Invoke();
    }

    async Task LoadSettingsAsync()
    {
        Settings = (await client.AskAsync(new Request { Type = RequestType.GetSettings })).Settings;
        SettingsLoaded?.Invoke();
    }

    /// <summary>Changes the settings here now and sends them once the user pauses.</summary>
    public void Edit(Func<Settings, Settings> change)
    {
        if (Settings is null) return;
        Settings = change(Settings);
        save.Stop();
        save.Start();
        SettingsEdited?.Invoke();
    }

    /// <summary>Changes them all at once, so every page has to show them again.</summary>
    public void Replace(Settings settings)
    {
        if (Settings is null) return;
        Edit(_ => settings);
        SettingsLoaded?.Invoke();
    }

    public async Task SaveNowAsync()
    {
        save.Stop();
        if (Settings is null) return;
        string? problem = null;
        try { await client.AskAsync(new Request { Type = RequestType.SetSettings, Settings = Settings }); }
        catch (Exception e) when (e is ServiceUnavailableException or ProtocolException) { problem = e.Message; }

        if (problem is not null && !save.IsEnabled)
        {
            // Show what the service really has, not what the user hoped for.
            try { await LoadSettingsAsync(); }
            catch (Exception e) when (e is ServiceUnavailableException or ProtocolException) { Settings = null; }
        }
        SettingsSaved?.Invoke(problem);
    }

    /// <summary>Does one thing and returns null, or the reason it didn't work.</summary>
    public async Task<string?> DoAsync(Request request)
    {
        string? problem = null;
        try { await client.AskAsync(request); }
        catch (Exception e) when (e is ServiceUnavailableException or ProtocolException) { problem = e.Message; }
        await RefreshAsync();
        return problem;
    }

    /// <summary>Shows the controllers live, or stops.</summary>
    public void Watch(bool live)
    {
        if (watching == live) return;
        watching = live;
        _ = SendAsync();

        async Task SendAsync()
        {
            try { await client.AskAsync(new Request { Type = RequestType.SubscribeInput, Live = live }); }
            catch (Exception e) when (e is ServiceUnavailableException or ProtocolException)
            {
                if (watching == live) watching = false; // tried again at the next status
            }
        }
    }
}
