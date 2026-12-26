using System.Buffers.Binary;
using System.Text.Json;
using WinSense.Core.Config;

namespace WinSense.Core.Ipc;

/// <summary>The peer sent something that isn't our protocol. The connection should be closed.</summary>
public sealed class ProtocolException(string message) : Exception(message);

/// <summary>
/// Messages between the app and the service: a 4-byte little-endian length, then that many bytes of JSON.
/// </summary>
public static class Protocol
{
    public const string PipeName = "WinSenseController";
    public const int Version = 1;
    public const int MaxMessage = 64 * 1024;
    public const int MaxControllers = 4;

    // The same rules as the settings file, without the indentation that makes the file easy to read.
    static readonly CoreJson Json = new(new JsonSerializerOptions(CoreJson.Default.Options!) { WriteIndented = false });

    /// <summary>Reads one message. Returns null when the other side closed the connection between messages.</summary>
    public static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancel)
    {
        byte[] header = new byte[4];
        int got = await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, cancel).ConfigureAwait(false);
        if (got == 0) return null;
        if (got < 4) throw new ProtocolException("The message was cut short.");

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxMessage) throw new ProtocolException("The message had an invalid size.");

        byte[] body = new byte[length];
        got = await stream.ReadAtLeastAsync(body, length, throwOnEndOfStream: false, cancel).ConfigureAwait(false);
        if (got < length) throw new ProtocolException("The message was cut short.");
        return body;
    }

    static byte[] Frame(byte[] body)
    {
        if (body.Length > MaxMessage) throw new ProtocolException("The message is too large to send.");
        byte[] frame = new byte[body.Length + 4];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    public static byte[] Encode(Request request) => Frame(JsonSerializer.SerializeToUtf8Bytes(request with { V = Version }, Json.Request));
    public static byte[] Encode(Response response) => Frame(JsonSerializer.SerializeToUtf8Bytes(response with { V = Version }, Json.Response));

    /// <summary>
    /// Checks a message from the app completely. Returns null and an error to send back if anything about it is wrong.
    /// Settings in the returned request have already been validated.
    /// </summary>
    public static Request? ParseRequest(ReadOnlySpan<byte> body, out string error)
    {
        Request? request;
        try { request = JsonSerializer.Deserialize(body, Json.Request); }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            error = "The message wasn't valid.";
            return null;
        }

        error = Check(ref request);
        return error.Length == 0 ? request : null;
    }

    static string Check(ref Request? r)
    {
        if (r is null) return "The message was empty.";
        if (r.V != Version) return "The app and the service are different versions. Reinstall WinSenseController.";
        if (r.Id < 0 || !Enum.IsDefined(r.Type)) return "The message type isn't known.";

        switch (r.Type)
        {
            case RequestType.SetSettings:
                if (r.Settings is null) return "The settings were missing.";
                var problems = new List<string>();
                Settings clean = SettingsValidator.Clean(r.Settings, problems);
                if (problems.Count > 0) return problems[0];
                r = r with { Settings = clean };
                return "";
            case RequestType.SetPower:
                return r.Power is { } power && Enum.IsDefined(power) ? "" : "The on/off choice was missing.";
            case RequestType.TestRumble:
                return r.Controller is >= 1 and <= MaxControllers ? "" : "The controller number wasn't valid.";
            case RequestType.SubscribeInput:
                return r.Controller is >= 0 and <= MaxControllers ? "" : "The controller number wasn't valid.";
            default:
                return "";
        }
    }

    /// <summary>For the app. The service is trusted, but a damaged answer must not crash the window.</summary>
    public static Response ParseResponse(ReadOnlySpan<byte> body)
    {
        try
        {
            if (JsonSerializer.Deserialize(body, Json.Response) is { } response && response.V == Version) return response;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { }
        throw new ProtocolException("The service sent an answer this version doesn't understand.");
    }
}
