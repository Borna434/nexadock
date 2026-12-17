using NexaDock.Core.Devices;
using NexaDock.Core.Widgets;

namespace NexaDock.Tests;

public class HidPpTests
{
    private static byte[] Reply(params byte[] head)
    {
        var r = new byte[HidPp.LongReportLength];
        head.CopyTo(r, 0);
        return r;
    }

    [Fact]
    public void Request_is_a_long_report_with_our_software_id()
    {
        var r = HidPp.Request(1, 0x08, 1, 0x10, 0x04);
        Assert.Equal(20, r.Length);
        Assert.Equal(new byte[] { 0x11, 0x01, 0x08, 0x1B, 0x10, 0x04 }, r[..6]);
    }

    [Fact]
    public void Match_tells_answers_errors_and_unrelated_reports_apart()
    {
        var req = HidPp.Request(1, 0x08, 1);
        Assert.Equal(HidPp.ReplyKind.Answer, HidPp.Match(req, Reply(0x11, 0x01, 0x08, 0x1B, 53)));
        Assert.Equal(HidPp.ReplyKind.Error, HidPp.Match(req, Reply(0x11, 0x01, 0xFF, 0x08, 0x1B, 0x05)));
        Assert.Equal(HidPp.ReplyKind.Unrelated, HidPp.Match(req, Reply(0x11, 0x02, 0x08, 0x1B)));     // other device
        Assert.Equal(HidPp.ReplyKind.Unrelated, HidPp.Match(req, Reply(0x11, 0x01, 0x08, 0x00)));     // device event, not our id
        Assert.Equal(HidPp.ReplyKind.Unrelated, HidPp.Match(req, Reply(0x10, 0x01, 0x8F, 0x08, 0x1B, 0x08, 0)[..7])); // short report
        Assert.Equal(HidPp.ReplyKind.Unrelated, HidPp.Match(req, ReadOnlySpan<byte>.Empty));
    }

    [Theory]
    [InlineData(53, 0x08, 0, 0, 53, false)] // measured on a PRO X Wireless on its receiver
    [InlineData(53, 0x08, 1, 1, 53, true)]  // the same mouse on its cable
    [InlineData(100, 0x08, 3, 1, 100, true)] // full, still plugged in
    [InlineData(0, 0x02, 0, 0, 20, false)]  // level only: low
    [InlineData(250, 0, 0, 0, 100, false)]  // garbage percentage is clamped
    public void Unified_battery(byte soc, byte flags, byte charging, byte external, int percent, bool isCharging)
    {
        var (p, c) = HidPp.ParseUnified(Reply(0x11, 1, 8, 0x1B, soc, flags, charging, external));
        Assert.Equal(percent, p);
        Assert.Equal(isCharging, c);
    }

    [Fact]
    public void Battery_status_and_voltage()
    {
        Assert.Equal((70, false), HidPp.ParseStatus(Reply(0x11, 1, 8, 0x0B, 70, 50, 0)));
        Assert.Equal((90, true), HidPp.ParseStatus(Reply(0x11, 1, 8, 0x0B, 90, 100, 1)));
        Assert.Equal((100, true), HidPp.ParseVoltage(Reply(0x11, 1, 8, 0x0B, 0x10, 0x68, 0x80))); // 4200 mV
    }

    [Theory]
    [InlineData(4300, 100)]
    [InlineData(4186, 100)]
    [InlineData(3811, 50)]
    [InlineData(3500, 0)]
    [InlineData(3000, 0)]
    public void Voltage_curve(int mv, int percent) => Assert.Equal(percent, HidPp.VoltageToPercent(mv));

    [Fact]
    public void Voltage_curve_never_goes_backwards()
    {
        var last = -1;
        for (var mv = 3400; mv <= 4300; mv += 5)
        {
            var p = HidPp.VoltageToPercent(mv);
            Assert.InRange(p, last, 100);
            last = p;
        }
    }

    [Fact]
    public void Distinct_keeps_one_entry_per_device_and_puts_the_mouse_first()
    {
        var list = HidPp.Distinct(
        [
            new("G915", PeripheralKind.Keyboard, 80, false, false),
            new("PRO X Wireless", PeripheralKind.Mouse, 53, false, false),
            new("PRO X Wireless", PeripheralKind.Mouse, 53, true, false),
        ]);

        Assert.Equal(2, list.Count);
        Assert.Equal("PRO X Wireless", list[0].Name);
        Assert.True(list[0].IsCharging);
    }

    [Fact]
    public void Widget_is_in_the_catalog_and_arranged_on_the_right()
    {
        Assert.NotNull(WidgetCatalog.Get(WidgetTypes.DeviceBattery));
        var layout = WidgetArranger.Arrange(
        [
            Core.Models.WidgetPlacement.Create(WidgetTypes.Clock),
            Core.Models.WidgetPlacement.Create(WidgetTypes.DeviceBattery),
            Core.Models.WidgetPlacement.Create(WidgetTypes.Apps),
        ]);
        Assert.Equal([WidgetTypes.Apps, WidgetTypes.DeviceBattery, WidgetTypes.Clock], layout.Select(w => w.TypeId));
    }
}
