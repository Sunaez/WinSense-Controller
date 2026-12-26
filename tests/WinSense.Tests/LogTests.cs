using WinSense.Core.Logging;

namespace WinSense.Tests;

public class LogTests
{
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public void Repeated_messages_become_one_line_with_a_count()
    {
        using var folder = new TempFolder();
        var clock = new Clock();
        using (var log = new RollingLog(folder.Path, clock: clock))
        {
            log.Info("Started.");
            for (int i = 0; i < 12; i++)
            {
                log.Warning("Try again.");
                clock.Now += TimeSpan.FromSeconds(1);
            }
            log.Info("Done.");
        }
        Assert.Equal(
            ["2026-01-02 03:04:05  Info     Started.",
             "2026-01-02 03:04:05  Warning  Try again.  (x12, last at 2026-01-02 03:04:16)",
             "2026-01-02 03:04:17  Info     Done."],
            File.ReadAllLines(Path.Combine(folder.Path, RollingLog.FileName)));

        List<LogEntry> read = RollingLog.ReadAll(folder.Path);
        Assert.Equal(new LogEntry(new(2026, 1, 2, 3, 4, 5), LogLevel.Warning, "Try again.", 12, new(2026, 1, 2, 3, 4, 16)), read[1]);
        Assert.Equal(["Started.", "Try again.", "Done."], read.Select(e => e.Message));
    }

    [Fact]
    public void Never_more_than_the_allowed_files_and_size_and_the_newest_lines_are_kept()
    {
        using var folder = new TempFolder();
        using (var log = new RollingLog(folder.Path, maxSize: 2000))
            for (int i = 0; i < 1000; i++) log.Info($"Message number {i}");

        FileInfo[] files = new DirectoryInfo(folder.Path).GetFiles();
        Assert.Equal(5, files.Length);
        Assert.All(files, f => Assert.InRange(f.Length, 1, 2100));
        List<LogEntry> read = RollingLog.ReadAll(folder.Path);
        Assert.Equal("Message number 999", read[^1].Message);
        for (int i = 1; i < read.Count; i++) // in order, with nothing missing in between
            Assert.Equal(int.Parse(read[i - 1].Message[15..]) + 1, int.Parse(read[i].Message[15..]));
    }

    [Fact]
    public void Reopening_continues_the_same_file_and_it_can_be_read_while_open()
    {
        using var folder = new TempFolder();
        using (var log = new RollingLog(folder.Path)) log.Info("First run.");
        using var second = new RollingLog(folder.Path);
        second.Info("Second run.");
        Assert.Equal(2, RollingLog.ReadAll(folder.Path).Count);
    }

    [Fact]
    public void Line_breaks_cannot_fake_extra_entries()
    {
        using var folder = new TempFolder();
        using var log = new RollingLog(folder.Path);
        log.Error("One\r\n2026-01-01 00:00:00  Info     Two");
        Assert.Single(RollingLog.ReadAll(folder.Path));
    }

    [Fact]
    public void A_folder_that_cannot_be_written_is_ignored()
    {
        using var log = new RollingLog(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid()));
        log.Info("Nobody will see this.");
        Assert.Empty(RollingLog.ReadAll("/nowhere/at/all"));
    }

    [Theory]
    [InlineData(""), InlineData("hello"), InlineData("2026-99-99 00:00:00  Info     x"), InlineData("2026-01-01 00:00:00  Loud     x")]
    public void Unreadable_lines_are_skipped(string line) => Assert.False(LogEntry.TryParse(line, out _));
}
