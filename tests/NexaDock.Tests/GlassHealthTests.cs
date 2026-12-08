using NexaDock.Core.Diagnostics;

namespace NexaDock.Tests;

public class GlassHealthTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Gives_up_after_three_repairs_within_ten_minutes()
    {
        var health = new GlassHealth();
        Assert.False(health.RecordRepair(T0));
        Assert.False(health.RecordRepair(T0.AddMinutes(4)));
        Assert.True(health.RecordRepair(T0.AddMinutes(9)));
    }

    [Fact]
    public void Old_repairs_are_forgotten()
    {
        var health = new GlassHealth();
        health.RecordRepair(T0);
        health.RecordRepair(T0.AddMinutes(5));
        Assert.False(health.RecordRepair(T0.AddMinutes(12)));
        Assert.Equal(2, health.RecentRepairs);
    }
}
