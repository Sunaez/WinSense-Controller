using System.Text.Json.Serialization;
using WinSense.Core.Config;
using WinSense.Core.Input;

namespace WinSense.Core.Ipc;

public enum RequestType
{
    GetStatus = 1,
    GetSettings,
    SetSettings,
    SetPower,
    Reconnect,
    TestRumble,
    SubscribeInput,
}

public enum PowerMode
{
    On = 1,
    Off,
    OffUntilRestart,
}

/// <summary>A message from the app. The service treats every field as untrusted.</summary>
public sealed record Request
{
    /// <summary>Filled in when the message is sent, so a missing one can be told apart.</summary>
    public int V { get; set; }
    /// <summary>Chosen by the app and repeated in the answer.</summary>
    public int Id { get; set; }
    public RequestType Type { get; set; }
    /// <summary>For <see cref="RequestType.SetSettings"/>.</summary>
    public Settings? Settings { get; set; }
    /// <summary>For <see cref="RequestType.SetPower"/>.</summary>
    public PowerMode? Power { get; set; }
    /// <summary>For <see cref="RequestType.TestRumble"/>: 1 to 4.</summary>
    public int? Controller { get; set; }
    /// <summary>For <see cref="RequestType.SubscribeInput"/>: true to see every controller live, false to stop.</summary>
    public bool? Live { get; set; }
}

public enum ResponseType
{
    Ok = 1,
    Error,
    Status,
    Settings,
    /// <summary>Live input. Sent without being asked each time, with Id 0.</summary>
    Input,
}

public sealed record Response
{
    /// <summary>Filled in when the message is sent, so a missing one can be told apart.</summary>
    public int V { get; set; }
    public int Id { get; set; }
    public ResponseType Type { get; set; }
    public string? Error { get; set; }
    public StatusReport? Status { get; set; }
    public Settings? Settings { get; set; }
    /// <summary>Every controller that can be shown. Empty when there is nothing to show.</summary>
    public LiveInput[]? Input { get; set; }
}

public enum ServiceState
{
    Working = 1,
    Waiting,
    Off,
    Blocked,
    DriverMissing,
    /// <summary>Something else went wrong; see <see cref="StatusReport.Problem"/>.</summary>
    Problem,
}

public sealed record StatusReport
{
    public ServiceState State { get; set; }
    /// <summary>True when the service comes back on by itself after a restart.</summary>
    public bool OffUntilRestart { get; set; }
    /// <summary>The program blocking the controller, when known.</summary>
    public string? BlockedBy { get; set; }
    public string? Problem { get; set; }
    public bool StartsWithWindows { get; set; }
    public bool HidHideInstalled { get; set; }
    public string Version { get; set; } = "";
    public ControllerStatus[] Controllers { get; set; } = [];
}

public enum ConnectionType
{
    Usb = 1,
    Bluetooth,
}

public sealed record ControllerStatus
{
    /// <summary>1 to 4. Stays the same while the controller is connected.</summary>
    public int Id { get; set; }
    public PadModel Model { get; set; }
    /// <summary>The name its own settings are kept under, see <see cref="PadKey"/>. Null if it can't be told apart.</summary>
    public string? Key { get; set; }
    public ConnectionType Connection { get; set; }
    public BatteryState Battery { get; set; }
    public int BatteryPercent { get; set; }
    public bool RumbleAvailable { get; set; }
    /// <summary>True if other programs can use the controller too, by choice or because sole access was refused. Games may then see two.</summary>
    public bool Shared { get; set; }
    public long ConnectedSeconds { get; set; }
}

/// <summary>What the controller is doing now, before remapping and dead zones.</summary>
public sealed record LiveInput
{
    public int Controller { get; set; }
    public uint Buttons { get; set; }
    public byte LeftX { get; set; }
    public byte LeftY { get; set; }
    public byte RightX { get; set; }
    public byte RightY { get; set; }
    public byte LeftTrigger { get; set; }
    public byte RightTrigger { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    MaxDepth = 8,
    WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(Response))]
internal sealed partial class CoreJson : JsonSerializerContext;
