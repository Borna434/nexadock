using NexaDock.Core.Devices;

namespace NexaDock.Tests;

public class SteelSeriesTests
{
    private static byte[] Report(params byte[] head)
    {
        var r = new byte[65];
        head.CopyTo(r, 0);
        return r;
    }

    [Fact]
    public void Reply_measured_on_an_Arctis_7P_plus()
    {
        // 00 B0 03 03 03: report id, command, connected, level 3 of 4, not charging.
        var b = SteelSeries.Parse("Arctis 7P+", Report(0x00, 0xB0, 0x03, 0x03, 0x03));
        Assert.NotNull(b);
        Assert.Equal(75, b!.Percent);
        Assert.False(b.IsCharging);
        Assert.Equal(PeripheralKind.Headset, b.Kind);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 100)]
    [InlineData(9, 100)] // out of range is clamped
    public void Levels_map_to_quarters(byte level, int percent) =>
        Assert.Equal(percent, SteelSeries.Parse("x", Report(0, 0xB0, 0x03, level, 0x03))!.Percent);

    [Fact]
    public void Off_headset_and_other_reports_give_nothing()
    {
        Assert.Null(SteelSeries.Parse("x", Report(0, 0xB0, 0x01, 0x04, 0x00))); // headset off
        Assert.Null(SteelSeries.Parse("x", Report(0, 0xB7, 0x03, 0x04, 0x00))); // another report
        Assert.Null(SteelSeries.Parse("x", new byte[] { 0, 0xB0, 3 }));         // too short
        Assert.True(SteelSeries.Parse("x", Report(0, 0xB0, 0x03, 0x02, 0x01))!.IsCharging);
    }

    [Fact]
    public void Request_and_product_ids()
    {
        var r = SteelSeries.Request(65);
        Assert.Equal(65, r.Length);
        Assert.Equal(new byte[] { 0x00, 0xB0, 0x00 }, r[..3]);
        Assert.Equal(0x2212, SteelSeries.ProductId(@"\\?\hid#vid_1038&pid_2212&mi_03#7&116ce267&0&0000#{4d1e55b2}"));
        Assert.Null(SteelSeries.ProductId(@"\\?\hid#vid_1038"));
        Assert.Equal("Arctis 7P+", SteelSeries.Headsets[0x2212]);
    }
}

public class BatteryMemoryTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 1, 0, 0);
    private static readonly PeripheralBattery Mouse = new("PRO X Wireless", PeripheralKind.Mouse, 45, false, false);
    private static readonly PeripheralBattery Headset = new("Arctis 7P+", PeripheralKind.Headset, 75, false, false);

    [Fact]
    public void Mouse_first_then_headset()
    {
        var m = new BatteryMemory();
        var r = m.Update([Headset, Mouse], T0);
        Assert.Equal(["PRO X Wireless", "Arctis 7P+"], r.Select(x => x.Battery.Name));
        Assert.All(r, x => Assert.False(x.IsAsleep));
    }

    [Fact]
    public void Sleeping_mouse_keeps_its_last_reading_while_the_headset_still_answers()
    {
        var m = new BatteryMemory();
        m.Update([Mouse, Headset], T0);
        var r = m.Update([Headset with { Percent = 50 }], T0.AddMinutes(10));

        Assert.Equal(2, r.Count);
        Assert.True(r[0].IsAsleep);
        Assert.Equal(45, r[0].Battery.Percent);
        Assert.Equal(T0, r[0].ReadAt);
        Assert.False(r[1].IsAsleep);
        Assert.Equal(50, r[1].Battery.Percent);
    }

    [Fact]
    public void Headset_that_is_off_disappears_at_once()
    {
        var m = new BatteryMemory();
        m.Update([Mouse, Headset], T0);
        var r = m.Update([Mouse], T0.AddMinutes(3));
        Assert.Equal(["PRO X Wireless"], r.Select(x => x.Battery.Name));
    }

    [Fact]
    public void Asleep_reading_expires()
    {
        var m = new BatteryMemory();
        m.Update([Mouse], T0);
        Assert.Single(m.Update([], T0.AddHours(5)));
        Assert.Empty(m.Update([], T0.AddHours(7)));
    }
}
