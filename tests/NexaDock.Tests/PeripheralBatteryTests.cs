using NexaDock.Core.Devices;

namespace NexaDock.Tests;

/// <summary>Replies are built from the documented layouts; no such device was at hand to measure.</summary>
public class PeripheralBatteryTests
{
    private static byte[] Bytes(int length, params (int At, int Value)[] set)
    {
        var r = new byte[length];
        foreach (var (at, value) in set)
        {
            r[at] = (byte)value;
        }

        return r;
    }

    private static HeadsetModel Model(int vendor, int product) => Headsets.Models.Single(m => m.Vendor == vendor && m.Product == product);

    private static (int, bool)? Read(int vendor, int product, params byte[]?[] answers) =>
        Headsets.Read(Model(vendor, product), answers) is { } b ? (b.Percent, b.IsCharging) : null;

    [Fact]
    public void Nova_headsets_in_steps_and_in_percent()
    {
        Assert.Equal((75, false), Read(0x1038, 0x2202, Bytes(65, (1, 0xB0), (3, 3), (4, 3))));
        Assert.Equal((100, true), Read(0x1038, 0x2202, Bytes(65, (1, 0xB0), (3, 9), (4, 1))));
        Assert.Null(Read(0x1038, 0x2202, Bytes(65, (1, 0xB0), (3, 3), (4, 0)))); // off
        Assert.Equal((62, false), Read(0x1038, 0x22A1, Bytes(65, (1, 0xB0), (3, 62), (4, 3))));
        Assert.Equal((41, true), Read(0x1038, 0x2232, Bytes(65, (1, 0xB0), (4, 41), (5, 1))));
        Assert.Null(Read(0x1038, 0x2232, Bytes(65, (1, 0xB0), (2, 2), (4, 41))));
        Assert.Equal((50, true), Read(0x1038, 0x12E0, Bytes(64, (0, 6), (1, 0xB0), (6, 4), (15, 2))));
        Assert.Null(Read(0x1038, 0x12E0, Bytes(64, (0, 6), (1, 0xB0), (6, 4), (15, 1))));
    }

    [Fact]
    public void Older_Arctis_headsets()
    {
        Assert.Equal((88, false), Read(0x1038, 0x12B3, Bytes(31, (0, 6), (1, 0x12), (3, 88))));
        Assert.Null(Read(0x1038, 0x12B3, Bytes(31, (0, 6), (1, 0x12), (2, 1), (3, 88))));
        Assert.Equal((45, false), Read(0x1038, 0x12AD, Bytes(31, (0, 6), (1, 0x18), (2, 45))));
        Assert.Null(Read(0x1038, 0x12AD, Bytes(31, (0, 6), (1, 0x18)))); // nothing behind the dongle
    }

    [Fact]
    public void HyperX_headsets()
    {
        Assert.Equal((77, true), Read(0x03F0, 0x0696, Bytes(20, (7, 77)), Bytes(20, (4, 1))));
        Assert.Equal((77, false), Read(0x03F0, 0x0696, Bytes(20, (7, 77)), null)); // charging unanswered
        Assert.Equal((60, true), Read(0x03F0, 0x02CC, Bytes(64, (6, 2)), Bytes(64, (6, 60)), Bytes(64, (6, 1))));
        Assert.Null(Read(0x03F0, 0x02CC, Bytes(64, (6, 1)), Bytes(64, (6, 60)), null)); // not linked
        Assert.Equal((90, false), Read(0x03F0, 0x098D, Bytes(31), Bytes(31), Bytes(31, (3, 90))));
        Assert.Null(Read(0x03F0, 0x098D, Bytes(31, (3, 1)), Bytes(31), Bytes(31, (3, 90))));
        Assert.Equal((33, true), Read(0x03F0, 0x08BE, Bytes(64, (2, 1)), Bytes(64, (2, 33), (3, 1))));
        Assert.Null(Read(0x03F0, 0x08BE, Bytes(64), Bytes(64, (2, 33))));
        Assert.Equal((50, false), Read(0x0951, 0x1723, Bytes(20, (3, 3811 >> 8), (4, 3811 & 0xFF))));
        Assert.Null(Read(0x0951, 0x1723, Bytes(20, (3, 0x10), (4, 0x20)))); // charging: no level in the voltage
    }

    [Fact]
    public void Corsair_Void_ignores_the_microphone_bit_and_a_headset_that_is_off()
    {
        Assert.Equal((57, false), Read(0x1B1C, 0x0A14, Bytes(5, (0, 0x64), (2, 57 | 0x80), (4, 1))));
        Assert.Equal((57, true), Read(0x1B1C, 0x0A14, Bytes(5, (0, 0x64), (2, 57), (4, 5))));
        Assert.Null(Read(0x1B1C, 0x0A14, Bytes(5, (0, 0x64), (2, 57), (4, 0))));
    }

    [Fact]
    public void An_unanswered_or_impossible_level_gives_nothing()
    {
        foreach (var model in Headsets.Models)
        {
            Assert.Null(Headsets.Read(model, new byte[]?[model.Protocol.Queries.Length]));
        }

        Assert.Null(Read(0x1038, 0x22A1, Bytes(65, (1, 0xB0), (3, 200), (4, 3))));
    }

    /// <summary>Whatever a device answers within the accepted length, reading it must not throw.</summary>
    [Fact]
    public void The_shortest_accepted_reply_can_be_read()
    {
        foreach (var model in Headsets.Models)
        {
            var answers = model.Protocol.Queries.Select(q => q.ReplyHeader.Select(b => (byte)(b < 0 ? 1 : b)).ToArray()).ToArray();
            for (var i = 0; i < answers.Length; i++)
            {
                Assert.True(model.Protocol.Queries[i].IsReply(answers[i]));
                Assert.False(model.Protocol.Queries[i].IsReply(answers[i].AsSpan(0, answers[i].Length - 1)));
            }

            Headsets.Read(model, answers);
        }
    }

    [Fact]
    public void Headsets_are_found_by_exact_id_and_interface()
    {
        Assert.Equal("Arctis Nova 7", Headsets.Find(@"\\?\hid#vid_1038&pid_2202&mi_03#8&1&0&0000#{x}")!.Name);
        Assert.NotNull(Headsets.Find(@"\\?\HID#VID_1038&PID_12E0&MI_04#x"));
        Assert.Null(Headsets.Find(@"\\?\hid#vid_1038&pid_12e0&mi_00#x"));
        Assert.Null(Headsets.Find(@"\\?\hid#vid_1038&pid_ffff&mi_00#x"));
        Assert.Null(Headsets.Find(@"\\?\hid#vid_1038&pid_22"));
        Assert.DoesNotContain(Headsets.Models, m => m.Vendor == 0x1038 && SteelSeries.Headsets.ContainsKey(m.Product));
    }

    [Fact]
    public void Razer_request_and_answers()
    {
        var request = Razer.Request(0x1F, Razer.Level);
        Assert.Equal(91, request.Length);
        Assert.Equal((0x1F, 2, 7, 0x80), (request[2], request[6], request[7], request[8]));
        Assert.Equal(2 ^ 7 ^ 0x80, request[89]);

        byte[] Answer(byte status, byte level)
        {
            var r = Razer.Request(0x1F, Razer.Level);
            r[1] = status;
            r[10] = level;
            r[89] = Razer.Checksum(r);
            return r;
        }

        Assert.Null(Razer.IsAnswer(request, Razer.Level)); // our own request read back
        Assert.Null(Razer.IsAnswer(Answer(1, 0), Razer.Level)); // busy
        Assert.True(Razer.IsAnswer(Answer(2, 128), Razer.Level));
        Assert.False(Razer.IsAnswer(Answer(4, 0), Razer.Level)); // the mouse is out of reach
        Assert.Null(Razer.IsAnswer(Answer(2, 128), Razer.ChargingState)); // answer to another question
        var damaged = Answer(2, 128);
        damaged[20] = 1;
        Assert.False(Razer.IsAnswer(damaged, Razer.Level));

        Assert.Equal(50, Razer.Parse("m", Answer(2, 128), [])!.Percent);
        Assert.Equal(100, Razer.Parse("m", Answer(2, 255), Answer(2, 1))!.Percent);
        Assert.True(Razer.Parse("m", Answer(2, 255), Answer(2, 1))!.IsCharging);
        Assert.Null(Razer.Parse("m", Answer(2, 0), []));
    }

    [Fact]
    public void Xbox_levels_are_estimates_and_a_cable_has_none()
    {
        Assert.Equal(100, XboxController.Parse(1, 2, 3)!.Percent);
        Assert.True(XboxController.Parse(1, 3, 1)!.IsEstimate);
        Assert.Null(XboxController.Parse(1, 1, 3)); // wired
        Assert.Null(XboxController.Parse(1, 0, 0)); // disconnected
        Assert.Null(XboxController.Parse(1, 0xFF, 0));
    }

    [Fact]
    public void Bluetooth_addresses_and_kinds()
    {
        Assert.Equal("66778899aabb", BluetoothIds.Address("Bluetooth#Bluetooth00:11:22:33:44:55-66:77:88:99:aa:bb"));
        Assert.Equal("66778899aabb", BluetoothIds.Address("BluetoothLE#BluetoothLE00:11:22:33:44:55-66:77:88:99:aa:bb"));
        Assert.Null(BluetoothIds.Address("nonsense"));
        Assert.Null(BluetoothIds.Address("a-b"));
        Assert.Equal(PeripheralKind.Headset, BluetoothIds.KindFromClass(0x240404));
        Assert.Equal(PeripheralKind.Keyboard, BluetoothIds.KindFromClass(0x002540));
        Assert.Equal(PeripheralKind.Mouse, BluetoothIds.KindFromClass(0x002580));
        Assert.Equal(PeripheralKind.Controller, BluetoothIds.KindFromClass(0x002508));
        Assert.Equal(PeripheralKind.Other, BluetoothIds.KindFromClass(0x5A020C)); // a phone
        Assert.Equal(PeripheralKind.Mouse, BluetoothIds.KindFromAppearance(15, 2));
        Assert.Equal(PeripheralKind.Controller, BluetoothIds.KindFromAppearance(15, 4));
    }

    [Fact]
    public void One_device_seen_by_two_sources_is_shown_once()
    {
        static PeripheralBattery B(string name, PeripheralKind kind, int percent) => new(name, kind, percent, false, false);
        var merged = PeripheralMerge.Merge(
            [B("Wireless Mouse MX Master 3", PeripheralKind.Mouse, 70), B("AirPods Pro", PeripheralKind.Earbuds, 80)],
            [B("MX Master 3", PeripheralKind.Mouse, 65), B("Someone's AirPods Pro", PeripheralKind.Headset, 90),
             B("WH-1000XM5", PeripheralKind.Headset, 40), B("Xbox Wireless Controller", PeripheralKind.Controller, 55)],
            [B("Xbox controller", PeripheralKind.Controller, 65), B("Xbox controller 2", PeripheralKind.Controller, 30)]);
        Assert.Equal(["AirPods Pro", "WH-1000XM5", "Wireless Mouse MX Master 3", "Xbox controller 2", "Xbox Wireless Controller"],
            merged.Select(b => b.Name).Order(StringComparer.OrdinalIgnoreCase));

        // AirPods this version cannot read itself still come from Windows.
        Assert.Single(PeripheralMerge.Merge([], [B("AirPods Max", PeripheralKind.Headset, 90)], []));
    }
}
