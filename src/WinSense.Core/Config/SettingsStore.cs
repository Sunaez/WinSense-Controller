using System.Text.Json;
using WinSense.Core.Ipc;

namespace WinSense.Core.Config;

/// <summary>Reads and writes the settings file. Loading never fails: at worst it returns the defaults and says why.</summary>
public sealed class SettingsStore(string folder)
{
    const int MaxFileSize = 256 * 1024;

    public string FilePath { get; } = Path.Combine(folder, "settings.json");

    /// <param name="problems">Plain English notes for the log. Empty when all is well or there is no file yet.</param>
    public Settings Load(out List<string> problems)
    {
        problems = [];
        try
        {
            var file = new FileInfo(FilePath);
            if (!file.Exists) return new Settings();
            if (file.Length > MaxFileSize) throw new InvalidDataException("the file is far too large");

            ReadOnlySpan<byte> json = File.ReadAllBytes(FilePath);
            if (json.StartsWith("\uFEFF"u8)) json = json[3..]; // some Windows editors add this mark
            Settings? read = JsonSerializer.Deserialize(json, CoreJson.Default.Settings);
            if (read is null) throw new InvalidDataException("the file is empty");
            return SettingsValidator.Clean(read, problems);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            problems.Add("The settings file couldn't be read, so the default settings are in use. " + Reason(e));
            KeepBadCopy();
            return new Settings();
        }
    }

    /// <summary>Writes a temporary file first, then swaps it in, so a power cut can't leave half a file.</summary>
    public void Save(Settings settings)
    {
        string temporary = FilePath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, settings, CoreJson.Default.Settings);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, FilePath, overwrite: true);
    }

    // The message of a JSON error can quote the file, so only say where the problem is.
    static string Reason(Exception e) => e switch
    {
        JsonException j => $"It isn't valid (line {j.LineNumber + 1}).",
        InvalidDataException => $"Reason: {e.Message}.",
        _ => $"Error {e.HResult & 0xFFFF}.",
    };

    void KeepBadCopy()
    {
        try { File.Copy(FilePath, Path.Combine(folder, "settings.bad.json"), overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
