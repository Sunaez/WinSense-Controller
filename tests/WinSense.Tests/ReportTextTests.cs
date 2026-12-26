using WinSense.Core;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;
using Xunit;

namespace WinSense.Tests;

public class ReportTextTests
{
    static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0);

    [Fact]
    public void It_has_the_facts_and_the_newest_log_line_first()
    {
        string text = ReportText.Build(new ReportFacts
        {
            Now = Now, AppVersion = "0.3.0", WindowsVersion = "Windows 11", DriverVersion = "1.22.0.0", Sentence = "Ready.", HidHideInstalled = true,
            Status = new StatusReport { State = ServiceState.Waiting, Version = "0.2.0", StartsWithWindows = true }, Programs = ["Steam", "DSX"],
            Log = [new LogEntry(Now, LogLevel.Info, "Older"), new LogEntry(Now, LogLevel.Error, "Newer")],
        });
        foreach (string part in new[] { "0.3.0", "0.2.0", "Windows 11", "1.22.0.0", "Ready.", "Steam, DSX" }) Assert.Contains(part, text);
        Assert.Matches(@"HidHide: +installed", text);
        Assert.True(text.IndexOf("Newer") < text.IndexOf("Older"));
    }

    [Fact]
    public void Names_and_addresses_are_removed()
    {
        string text = ReportText.Build(new ReportFacts
        {
            Now = Now, Private = ["Sam", "SAMS-PC"],
            Log = [new LogEntry(Now, LogLevel.Error, @"Failed for sam on SAMS-PC in C:\Users\Sam Smith\x with A0:B1:C2:D3:E4:F5 and a0b1c2d3e4f5, same thing")],
        });
        foreach (string secret in new[] { "Sam ", "SAMS-PC", "Smith", "A0:B1", "a0b1c2d3e4f5" }) Assert.DoesNotContain(secret, text);
        Assert.Contains("same thing", text);
        Assert.Contains("service", text, StringComparison.OrdinalIgnoreCase);
    }
}
