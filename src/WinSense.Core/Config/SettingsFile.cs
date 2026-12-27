using System.Text.Json;
using WinSense.Core.Ipc;

namespace WinSense.Core.Config;

/// <summary>
/// Settings as a file the user keeps, for a backup or another PC. It looks the same as the one the service keeps. Only
/// the app reads and writes these, so the service never opens a file somebody else chose.
/// </summary>
public static class SettingsFile
{
    public const int MaxSize = 256 * 1024;

    /// <summary>Whether it is on isn't a setting to carry over, so the file always says yes.</summary>
    public static byte[] Write(Settings settings) => JsonSerializer.SerializeToUtf8Bytes(settings with { Enabled = true }, CoreJson.Default.Settings);

    /// <summary>Null if the file can't be used, and then the only problem says why. Otherwise the problems are values that went back to normal.</summary>
    public static Settings? Read(ReadOnlySpan<byte> file, out List<string> problems)
    {
        problems = [];
        if (file.Length > MaxSize) return No("The file is far too large to be one with settings.", problems);
        try
        {
            ReadOnlySpan<byte> json = WithoutMark(file);
            // Any other JSON would count as "nothing was changed" and quietly put everything back to normal.
            var reader = new Utf8JsonReader(json);
            using (JsonDocument document = JsonDocument.ParseValue(ref reader))
            {
                if (document.RootElement is not { ValueKind: JsonValueKind.Object } all || !all.TryGetProperty("version", out JsonElement version)
                    || !version.TryGetInt32(out int number) || !all.TryGetProperty("buttons", out _)) return No(NotOurs, problems);
                if (number > Settings.CurrentVersion) return No("The file was made by a newer version of WinSenseController. Install that first.", problems);
            }
            return JsonSerializer.Deserialize(json, CoreJson.Default.Settings) is { } read ? SettingsValidator.Clean(read, problems) : No(NotOurs, problems);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { return No(NotOurs, problems); }
    }

    const string NotOurs = "That isn't a file with settings of WinSenseController, or it is damaged.";

    static Settings? No(string why, List<string> problems)
    {
        problems.Add(why);
        return null;
    }

    /// <summary>Some Windows editors put a mark at the start.</summary>
    internal static ReadOnlySpan<byte> WithoutMark(ReadOnlySpan<byte> json) => json.StartsWith("\uFEFF"u8) ? json[3..] : json;
}
