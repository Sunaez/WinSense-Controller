using System.Text;

namespace WinSense.Core.Logging;

public interface ILog
{
    void Info(string message);
    void Warning(string message);
    void Error(string message);
}

/// <summary>
/// A small log: 5 files of 1 MB at most. A message that repeats is counted on its existing line instead of adding more.
/// Logging must never break the service, so file errors are swallowed.
/// </summary>
public sealed class RollingLog(string folder, long maxSize = 1024 * 1024, int maxFiles = 5, TimeProvider? clock = null) : ILog, IDisposable
{
    public const string FileName = "winsense.log";

    readonly Lock gate = new();
    readonly TimeProvider clock = clock ?? TimeProvider.System;
    FileStream? file;
    LogEntry? last;
    long lastLineAt;

    public string FilePath { get; } = Path.Combine(folder, FileName);

    public void Info(string message) => Write(LogLevel.Info, message);
    public void Warning(string message) => Write(LogLevel.Warning, message);
    public void Error(string message) => Write(LogLevel.Error, message);

    public void Write(LogLevel level, string message)
    {
        // One entry is always one line.
        message = message.ReplaceLineEndings(" ").Trim();
        DateTime now = clock.GetLocalNow().DateTime;
        lock (gate)
        {
            try
            {
                file ??= Open();
                if (last is not null && last.Level == level && last.Message == message)
                {
                    last = last with { Count = last.Count + 1, LastTime = now };
                }
                else
                {
                    if (file.Length >= maxSize) Roll();
                    last = new LogEntry(now, level, message);
                    lastLineAt = file!.Length;
                }

                byte[] line = Encoding.UTF8.GetBytes(last.Format() + "\r\n");
                file.Position = lastLineAt;
                file.Write(line);
                file.SetLength(lastLineAt + line.Length);
                file.Flush();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Close();
            }
        }
    }

    // Others may read, and delete while cleaning up, but not write.
    FileStream Open() => new(FilePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read | FileShare.Delete);

    void Roll()
    {
        Close();
        string Old(int n) => Path.Combine(folder, $"winsense.{n}.log");
        File.Delete(Old(maxFiles - 1));
        for (int n = maxFiles - 2; n >= 1; n--)
            if (File.Exists(Old(n))) File.Move(Old(n), Old(n + 1), overwrite: true);
        File.Move(FilePath, Old(1), overwrite: true);
        file = Open();
    }

    void Close()
    {
        file?.Dispose();
        file = null;
        last = null;
    }

    public void Dispose()
    {
        lock (gate) Close();
    }

    /// <summary>All entries, oldest first. Lines that can't be read are skipped.</summary>
    public static List<LogEntry> ReadAll(string folder, int maxFiles = 5)
    {
        var entries = new List<LogEntry>();
        for (int n = maxFiles - 1; n >= 0; n--)
        {
            string path = Path.Combine(folder, n == 0 ? FileName : $"winsense.{n}.log");
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                    if (LogEntry.TryParse(line, out LogEntry entry)) entries.Add(entry);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return entries;
    }
}
