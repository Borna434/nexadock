namespace NexaDock.Core.Devices;

/// <summary>
/// SteelSeries wireless headsets of the Arctis 7+ family. Their battery is asked for with the
/// two-byte request 0x00 0xB0 on the vendor HID interface (usage page 0xFFC0); the reply reports
/// whether the headset is on, its level in five steps (0–4) and whether it charges. The same
/// protocol is used by the open-source HeadsetControl project.
/// </summary>
public static class SteelSeries
{
    public const string VendorTag = "vid_1038";
    public const ushort UsagePage = 0xFFC0;
    public const byte BatteryCommand = 0xB0;

    private const byte Offline = 0x01;
    private const byte Charging = 0x01;
    private const int MaxLevel = 4;

    /// <summary>Supported headsets by USB product id.</summary>
    public static IReadOnlyDictionary<int, string> Headsets { get; } = new Dictionary<int, string>
    {
        [0x220E] = "Arctis 7+",
        [0x2212] = "Arctis 7P+",
        [0x2216] = "Arctis 7X+",
        [0x2236] = "Arctis 7+ Destiny",
    };

    /// <summary>Product id from a HID path such as "\\?\hid#vid_1038&amp;pid_2212&amp;mi_03#…".</summary>
    public static int? ProductId(string path)
    {
        var i = path.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
        return i >= 0 && i + 8 <= path.Length && int.TryParse(path.AsSpan(i + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out var pid)
            ? pid
            : null;
    }

    /// <summary>The request, padded to the interface's output report length (report id 0 first).</summary>
    public static byte[] Request(int outputLength)
    {
        var r = new byte[Math.Max(2, outputLength)];
        r[1] = BatteryCommand;
        return r;
    }

    /// <summary>Whether a report (report id 0 first, as Windows returns it) answers the battery request.</summary>
    public static bool IsReply(ReadOnlySpan<byte> report) => report.Length >= 5 && report[1] == BatteryCommand;

    /// <summary>The battery, or null when the headset is off or out of range.</summary>
    public static PeripheralBattery? Parse(string name, ReadOnlySpan<byte> report)
    {
        if (!IsReply(report) || report[2] == Offline)
        {
            return null;
        }

        var level = Math.Clamp((int)report[3], 0, MaxLevel);
        return new PeripheralBattery(name, PeripheralKind.Headset, level * 100 / MaxLevel, report[4] == Charging, IsEstimate: false, DropWhenSilent: true);
    }
}
