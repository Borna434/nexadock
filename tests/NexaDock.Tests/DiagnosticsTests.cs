using NexaDock.Core.Abstractions;
using NexaDock.Core.Diagnostics;

namespace NexaDock.Tests;

public class DiagnosticsTests
{
    [Fact]
    public void Links_are_cut_to_their_host()
    {
        var line = "Fetching https://calendar.google.com/calendar/ical/abc%40gmail.com/private-123/basic.ics failed; webcal://x.example/feed?token=9";
        var scrubbed = DiagnosticReport.Scrub(line);
        Assert.Equal("Fetching https://calendar.google.com/… failed; webcal://x.example/…", scrubbed);
    }

    [Fact]
    public void Report_keeps_only_the_end_of_the_log()
    {
        var log = Enumerable.Range(1, 300).Select(i => $"line {i}").ToList();
        var report = DiagnosticReport.Build([("Version", "1.0")], null, log, tail: 10);
        Assert.Contains("Version: 1.0", report);
        Assert.Contains("(none)", report);
        Assert.Contains("line 300", report);
        Assert.Contains("line 291", report);
        Assert.DoesNotContain("line 290\n", report.Replace("\r", ""));
    }

    [Fact]
    public void Trend_warns_once_when_window_objects_keep_growing()
    {
        static ResourceUsage At(int gdi) => new(100 << 20, 100 << 20, 30 << 20, 900, gdi, 300, 30, TimeSpan.FromHours(1));
        var trend = new ResourceTrend();
        Assert.Empty(trend.Add(At(400)));
        Assert.Empty(trend.Add(At(900)));
        Assert.Single(trend.Add(At(2100)));
        Assert.Empty(trend.Add(At(2500)));
    }
}
