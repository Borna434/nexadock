namespace NexaDock.Core.Devices;

/// <summary>What kind of device reports its battery (HID++ feature 0x0005, getDeviceType).</summary>
public enum PeripheralKind
{
    Other,
    Keyboard,
    Mouse,
    Headset,
    Earbuds,
    Controller,
}

/// <param name="Percent">0–100.</param>
/// <param name="IsEstimate">True when the level is derived from the battery voltage.</param>
/// <param name="Parts">Separate levels of a device in parts (left/right earbud, case).</param>
/// <param name="DropWhenSilent">
/// The device is off or packed away when it does not answer (headsets, earbuds), unlike a mouse
/// that only sleeps: its last reading is not kept.
/// </param>
public sealed record PeripheralBattery(string Name, PeripheralKind Kind, int Percent, bool IsCharging, bool IsEstimate,
    IReadOnlyList<BatteryPart>? Parts = null, bool DropWhenSilent = false);

/// <param name="Key">"left", "right" or "case".</param>
public sealed record BatteryPart(string Key, int Percent, bool IsCharging);

/// <summary>Batteries of wireless peripherals the bar can read without vendor software.</summary>
public interface IPeripheralBatteryService
{
    /// <summary>Slow (device round trips, up to a second or two); call off the UI thread.</summary>
    IReadOnlyList<PeripheralBattery> Read();
}

/// <summary>
/// Pure parts of Logitech's HID++ 2.0 protocol: building long reports and reading the battery
/// replies. Hardware I/O lives in NexaDock.Windows.
/// </summary>
public static class HidPp
{
    public const byte LongReportId = 0x11;
    public const int LongReportLength = 20;

    /// <summary>Device index of a device plugged in by cable (not through a receiver).</summary>
    public const byte DirectIndex = 0xFF;

    /// <summary>Our software id, echoed back in replies so they can be told from device events.</summary>
    public const byte SoftwareId = 0x0B;

    public const ushort FeatureRoot = 0x0000;
    public const ushort FeatureNameAndType = 0x0005;
    public const ushort FeatureBatteryStatus = 0x1000;
    public const ushort FeatureBatteryVoltage = 0x1001;
    public const ushort FeatureUnifiedBattery = 0x1004;

    public static byte[] Request(byte device, byte featureIndex, byte function, params byte[] args)
    {
        var r = new byte[LongReportLength];
        r[0] = LongReportId;
        r[1] = device;
        r[2] = featureIndex;
        r[3] = (byte)((function << 4) | SoftwareId);
        Array.Copy(args, 0, r, 4, Math.Min(args.Length, r.Length - 4));
        return r;
    }

    public enum ReplyKind
    {
        Unrelated,
        Answer,
        Error,
    }

    /// <summary>Whether <paramref name="reply"/> answers <paramref name="request"/>.</summary>
    public static ReplyKind Match(byte[] request, ReadOnlySpan<byte> reply)
    {
        if (reply.Length < 7 || reply[0] != LongReportId || reply[1] != request[1])
        {
            return ReplyKind.Unrelated;
        }

        if (reply[2] == 0xFF && reply[3] == request[2] && reply[4] == request[3])
        {
            return ReplyKind.Error;
        }

        return reply[2] == request[2] && reply[3] == request[3] ? ReplyKind.Answer : ReplyKind.Unrelated;
    }

    /// <summary>Unified battery (0x1004) get_status: state of charge %, level flags, charging state.</summary>
    public static (int Percent, bool Charging) ParseUnified(ReadOnlySpan<byte> reply)
    {
        int percent = reply[4];
        if (percent == 0)
        {
            // Devices without a percentage report only a level: critical, low, good, full.
            var flags = reply[5];
            percent = (flags & 8) != 0 ? 100 : (flags & 4) != 0 ? 50 : (flags & 2) != 0 ? 20 : (flags & 1) != 0 ? 5 : 0;
        }

        var state = reply[6]; // 0 discharging, 1 charging, 2 slow charging, 3 complete, 4 error
        return (Math.Clamp(percent, 0, 100), state is 1 or 2 || (state == 3 && reply[7] != 0));
    }

    /// <summary>Battery status (0x1000) GetBatteryLevelStatus.</summary>
    public static (int Percent, bool Charging) ParseStatus(ReadOnlySpan<byte> reply)
    {
        var state = reply[6]; // 0 discharging, 1 recharging, 2 almost full, 3 full, 4 slow recharge
        return (Math.Clamp((int)reply[4], 0, 100), state is 1 or 2 or 3 or 4);
    }

    /// <summary>Battery voltage (0x1001) GetBatteryInfo, converted to an estimated percentage.</summary>
    public static (int Percent, bool Charging) ParseVoltage(ReadOnlySpan<byte> reply)
    {
        var millivolts = (reply[4] << 8) | reply[5];
        var charging = (reply[6] & 0x80) != 0;
        return (VoltageToPercent(millivolts), charging);
    }

    /// <summary>A typical Li-ion discharge curve (as used by open-source Logitech tools).</summary>
    public static int VoltageToPercent(int millivolts)
    {
        ReadOnlySpan<(int Mv, int Pct)> curve =
        [
            (4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60),
            (3811, 50), (3778, 40), (3751, 30), (3717, 20), (3671, 10), (3500, 0),
        ];

        if (millivolts >= curve[0].Mv)
        {
            return 100;
        }

        for (var i = 1; i < curve.Length; i++)
        {
            if (millivolts >= curve[i].Mv)
            {
                var (hiMv, hiPct) = curve[i - 1];
                var (loMv, loPct) = curve[i];
                return (int)Math.Round(loPct + (double)(millivolts - loMv) / (hiMv - loMv) * (hiPct - loPct));
            }
        }

        return 0;
    }

    /// <summary>getDeviceType of feature 0x0005.</summary>
    public static PeripheralKind KindFromType(byte type) => type switch
    {
        0 => PeripheralKind.Keyboard,
        3 or 4 or 5 => PeripheralKind.Mouse, // mouse, trackpad, trackball
        8 => PeripheralKind.Headset,
        _ => PeripheralKind.Other,
    };

    /// <summary>Keeps one entry per device name, preferring the one that reports charging (it is on the cable).</summary>
    public static IReadOnlyList<PeripheralBattery> Distinct(IEnumerable<PeripheralBattery> batteries) =>
        batteries
            .GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(b => b.IsCharging).First())
            .OrderBy(b => b.Kind == PeripheralKind.Mouse ? 0 : 1)
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
