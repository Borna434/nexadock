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
    private static readonly PeripheralBattery Headset = new("Arctis 7P+", PeripheralKind.Headset, 75, false, false, DropWhenSilent: true);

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
        Assert.Single(m.Update([], T0.AddDays(2.5)));
        Assert.Empty(m.Update([], T0.AddDays(3.5)));
    }

    [Fact]
    public void Sleeping_mouse_is_still_known_after_a_restart()
    {
        var before = new BatteryMemory();
        before.Update([Mouse, Headset], T0);

        var after = new BatteryMemory();
        after.Load(before.Save(), T0.AddMinutes(5));
        var known = Assert.Single(after.Readings); // the headset may be off by now
        Assert.True(known.IsAsleep);
        Assert.Equal(45, known.Battery.Percent);
        Assert.Equal(T0, known.ReadAt);

        // Only the headset answers, as in the report: the mouse stays. Then it wakes up.
        Assert.Equal(["PRO X Wireless", "Arctis 7P+"], after.Update([Headset], T0.AddMinutes(6)).Select(x => x.Battery.Name));
        Assert.All(after.Update([Headset, Mouse], T0.AddMinutes(7)), x => Assert.False(x.IsAsleep));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""[{"Name":"","Kind":0,"Percent":50},{"Name":"Old","Kind":0,"Percent":50,"ReadAt":"2020-01-01T00:00:00"},{"Name":"Odd","Kind":0,"Percent":900,"ReadAt":"2026-12-17T01:00:00"}]""")]
    public void Unusable_memory_is_ignored(string? saved)
    {
        var m = new BatteryMemory();
        m.Load(saved, T0);
        Assert.Empty(m.Readings);
    }

    [Theory]
    [InlineData(1, true, false, 8)]    // right after the start a headset alone does not end the search
    [InlineData(8, false, false, 8)]
    [InlineData(9, true, false, 180)]
    [InlineData(9, true, true, 60)]    // a sleeping mouse is noticed within a minute of waking up
    [InlineData(9, false, false, 60)]
    public void Looks_again_in_time(int looks, bool anyAnswered, bool anyAsleep, int seconds) =>
        Assert.Equal(seconds, NexaDock.UI.Widgets.DeviceBatteryWidget.NextLook(looks, anyAnswered, anyAsleep).TotalSeconds);
}

public class AirPodsTests
{
    // Broadcast measured from AirPods Pro 2 (USB-C): both earbuds 80 %, case not reporting.
    private static readonly byte[] Measured = Convert.FromHexString("07190124202B888F110004A5856DDA301A459D6AC54FD7E1878D7F");

    [Fact]
    public void Measured_broadcast()
    {
        var b = AirPods.Parse(Measured);
        Assert.NotNull(b);
        Assert.Equal("AirPods Pro 2", b!.Name);
        Assert.Equal(PeripheralKind.Earbuds, b.Kind);
        Assert.Equal(80, b.Percent);
        Assert.False(b.IsCharging);
        Assert.True(b.DropWhenSilent);
        Assert.Equal(["left", "right"], b.Parts!.Select(p => p.Key));
    }

    private static byte[] With(byte status, byte pods, byte flagsAndCase)
    {
        var d = (byte[])Measured.Clone();
        d[5] = status;
        d[6] = pods;
        d[7] = flagsAndCase;
        return d;
    }

    [Fact]
    public void Lowest_earbud_counts_and_case_is_a_part()
    {
        // Not flipped (status bit 0x20 set): left = low nibble, right = high nibble.
        var b = AirPods.Parse(With(0x2B, 0x93, 0x16))!;
        Assert.Equal(30, b.Percent);
        Assert.Equal(30, b.Parts!.Single(p => p.Key == "left").Percent);
        Assert.Equal(90, b.Parts!.Single(p => p.Key == "right").Percent);
        Assert.True(b.Parts!.Single(p => p.Key == "left").IsCharging);
        Assert.False(b.Parts!.Single(p => p.Key == "right").IsCharging);
        Assert.Equal(60, b.Parts!.Single(p => p.Key == "case").Percent);
        Assert.True(b.IsCharging);
    }

    [Fact]
    public void Flipped_primary_swaps_left_and_right()
    {
        var b = AirPods.Parse(With(0x0B, 0x93, 0x4F))!;
        Assert.Equal(90, b.Parts!.Single(p => p.Key == "left").Percent);
        Assert.Equal(30, b.Parts!.Single(p => p.Key == "right").Percent);
        Assert.False(b.IsCharging);
    }

    [Fact]
    public void One_earbud_out_of_range_and_nothing_known()
    {
        var one = AirPods.Parse(With(0x2B, 0xF7, 0x0F))!;
        Assert.Equal(70, one.Percent);
        Assert.Equal(["left"], one.Parts!.Select(p => p.Key));
        Assert.Null(AirPods.Parse(With(0x2B, 0xFF, 0x05)));
    }

    [Fact]
    public void Other_broadcasts_are_ignored()
    {
        var other = (byte[])Measured.Clone();
        other[3] = 0x99; // unknown model
        Assert.Null(AirPods.Parse(other));
        Assert.Null(AirPods.Parse(new byte[] { 0x10, 0x05, 0x01, 0x18 })); // another Apple message
        Assert.Null(AirPods.Parse(Measured.AsSpan(0, 6)));
    }
}