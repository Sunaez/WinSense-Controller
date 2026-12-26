using System.Text;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class ProtocolTests
{
    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    static async Task<byte[]> Unframe(byte[] frame) => (await Protocol.ReadFrameAsync(new MemoryStream(frame), Cancel))!;

    [Fact]
    public async Task Requests_survive_the_trip()
    {
        var sent = new Request { Id = 42, Type = RequestType.SetSettings, Settings = new Settings { RumbleStrength = 30, WarnGames = ["a.exe"] } };
        Request? got = Protocol.ParseRequest(await Unframe(Protocol.Encode(sent)), out string error);
        Assert.Equal("", error);
        Assert.Equal((42, RequestType.SetSettings, 30), (got!.Id, got.Type, got.Settings!.RumbleStrength));
        Assert.Equal(XboxButton.A, got.Settings.Buttons[PadButton.Cross]);
    }

    [Fact]
    public async Task Responses_survive_the_trip()
    {
        var sent = new Response
        {
            Id = 7, Type = ResponseType.Status,
            Status = new StatusReport
            {
                State = ServiceState.Blocked, BlockedBy = "HidHide", Version = "1.2.3",
                Controllers = [new ControllerStatus { Id = 2, Model = PadModel.DualShock4, Connection = ConnectionType.Bluetooth, Battery = BatteryState.Charging, BatteryPercent = 45, ConnectedSeconds = 90 }],
            },
        };
        Response got = Protocol.ParseResponse(await Unframe(Protocol.Encode(sent)));
        Assert.Equal((ServiceState.Blocked, "HidHide", "1.2.3"), (got.Status!.State, got.Status.BlockedBy, got.Status.Version));
        Assert.Equal(sent.Status.Controllers[0], got.Status.Controllers[0]);
    }

    [Theory]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"getStatus\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"getSettings\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"reconnect\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setPower\",\"power\":\"offUntilRestart\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"testRumble\",\"controller\":4}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"subscribeInput\",\"controller\":0}")]
    public void Valid_messages_are_accepted(string json) => Assert.NotNull(Protocol.ParseRequest(Encoding.UTF8.GetBytes(json), out _));

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("hello")]
    [InlineData("{\"v\":2,\"id\":1,\"type\":\"getStatus\"}")]
    [InlineData("{\"v\":1,\"id\":-1,\"type\":\"getStatus\"}")]
    [InlineData("{\"v\":1,\"id\":1}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"runProgram\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":99}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setPower\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setPower\",\"power\":9}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"testRumble\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"testRumble\",\"controller\":0}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"testRumble\",\"controller\":5}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"subscribeInput\",\"controller\":-1}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setSettings\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setSettings\",\"settings\":{\"leftStickDeadZone\":80}}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setSettings\",\"settings\":{\"warnGames\":[\"C:\\\\Windows\\\\cmd.exe\"]}}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setSettings\",\"settings\":{\"warnGames\":[null]}}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"setSettings\",\"settings\":{\"buttons\":{\"cross\":500}}}")]
    [InlineData("{\"v\":1,\"v\":1,\"id\":1,\"type\":\"getStatus\"}")]
    [InlineData("{\"v\":1,\"id\":1,\"type\":\"getStatus\"} extra")]
    [InlineData("{\"x\":[[[[[[[[[[[[1]]]]]]]]]]]],\"v\":1,\"id\":1,\"type\":\"getStatus\"}")]
    public void Malformed_messages_are_refused_with_a_reason(string json)
    {
        Assert.Null(Protocol.ParseRequest(Encoding.UTF8.GetBytes(json), out string error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Random_bytes_never_throw()
    {
        byte[] good = Protocol.Encode(new Request { Id = 1, Type = RequestType.SetSettings, Settings = new Settings() })[4..];
        var random = new Random(7);
        for (int i = 0; i < 5000; i++)
        {
            byte[] bad = [.. good];
            for (int n = random.Next(1, 6); n > 0; n--) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            Protocol.ParseRequest(bad, out _);
            byte[] noise = new byte[random.Next(200)];
            random.NextBytes(noise);
            Assert.Null(Protocol.ParseRequest(noise, out _));
        }
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF })]
    [InlineData(new byte[] { 1, 0, 1, 0 })] // 65537, one over the limit
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F })]
    [InlineData(new byte[] { 5, 0 })]
    [InlineData(new byte[] { 5, 0, 0, 0, 1, 2 })]
    public async Task Bad_frames_are_refused(byte[] bytes) =>
        await Assert.ThrowsAsync<ProtocolException>(() => Protocol.ReadFrameAsync(new MemoryStream(bytes), Cancel));

    [Fact]
    public async Task A_clean_close_is_not_an_error() => Assert.Null(await Protocol.ReadFrameAsync(new MemoryStream([]), Cancel));

    [Fact]
    public async Task Messages_split_into_single_bytes_are_put_back_together()
    {
        byte[] frame = Protocol.Encode(new Request { Id = 3, Type = RequestType.GetStatus });
        byte[]? body = await Protocol.ReadFrameAsync(new OneByteStream([.. frame, .. frame]), Cancel);
        Assert.Equal(3, Protocol.ParseRequest(body, out _)!.Id);
    }

    [Theory]
    [InlineData("{}"), InlineData("nope"), InlineData("{\"v\":9,\"type\":\"ok\"}")]
    public void The_app_rejects_answers_it_does_not_understand(string json) =>
        Assert.Throws<ProtocolException>(() => Protocol.ParseResponse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void The_largest_valid_settings_fit_in_one_message()
    {
        string[] games = [.. Enumerable.Range(0, SettingsValidator.MaxGames).Select(i => i.ToString("D3") + new string('\u6F22', SettingsValidator.MaxGameLength - 3))];
        byte[] frame = Protocol.Encode(new Request { Id = 1, Type = RequestType.SetSettings, Settings = new Settings { WarnGames = games } });
        Assert.True(frame.Length <= Protocol.MaxMessage);
        Assert.Equal(games, Protocol.ParseRequest(frame.AsSpan(4), out _)!.Settings!.WarnGames);
    }

    sealed class OneByteStream(byte[] data) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
