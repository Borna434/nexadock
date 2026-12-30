namespace NexaDock.Core.Devices;

/// <param name="Request">First bytes of the output report, report id first; the rest is zero.</param>
/// <param name="ReplyHeader">Bytes the answer must start with, report id first; -1 matches any byte.</param>
public sealed record HeadsetQuery(byte[] Request, int[] ReplyHeader)
{
    public bool IsReply(ReadOnlySpan<byte> report)
    {
        if (report.Length < ReplyHeader.Length)
        {
            return false;
        }

        for (var i = 0; i < ReplyHeader.Length; i++)
        {
            if (ReplyHeader[i] >= 0 && report[i] != ReplyHeader[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The request padded to the length Windows expects for this interface.</summary>
    public byte[] Report(int outputLength)
    {
        var r = new byte[outputLength];
        Request.CopyTo(r, 0);
        return r;
    }
}

/// <param name="UsagePage">HID usage page to talk to; 0 tries every interface of the dongle.</param>
/// <param name="Interface">USB interface in the device path ("mi_04"), or null.</param>
/// <param name="Queries">Asked in order. The first must be answered, the others are optional.</param>
/// <param name="Parse">Level and charging from the answers, or null when the headset is off or the level unknown.</param>
public sealed record HeadsetProtocol(ushort UsagePage, string? Interface, HeadsetQuery[] Queries, Func<byte[]?[], (int Percent, bool Charging)?> Parse);

public sealed record HeadsetModel(int Vendor, int Product, string Name, HeadsetProtocol Protocol);

/// <summary>
/// Wireless gaming headsets with their own USB dongle. Each is asked only for its status, on
/// exactly the product ids listed here; nothing is ever changed on the headset. The requests are
/// those documented by the open-source HeadsetControl project. The Arctis 7+ family is in
/// <see cref="SteelSeries"/>.
/// </summary>
public static class Headsets
{
    private const int SteelSeriesVendor = 0x1038, Hp = 0x03F0, Kingston = 0x0951, Corsair = 0x1B1C;

    // Arctis Nova: report id 0, then the echoed command.
    private static readonly HeadsetQuery NovaStatus = new([0x00, 0xB0], [0x00, 0xB0, -1, -1, -1, -1]);

    /// <summary>Nova 7 before its January 2026 firmware: five steps.</summary>
    private static readonly HeadsetProtocol Nova7Steps = new(0xFFC0, null, [NovaStatus], r => Nova7(r[0]!, steps: true));

    private static readonly HeadsetProtocol Nova7Percent = new(0xFFC0, null, [NovaStatus], r => Nova7(r[0]!, steps: false));

    private static (int, bool)? Nova7(byte[] r, bool steps) =>
        r[4] == 0 ? null : (steps ? Math.Min((int)r[3], 4) * 25 : r[3], r[4] is 1 or 2);

    private static readonly HeadsetProtocol Nova5 = new(0xFFC0, null, [NovaStatus], a =>
        a[0]! is var r && r[2] == 2 ? null : (r[4], r[5] == 1));

    private static readonly HeadsetProtocol NovaPro = new(0, "mi_04",
        [new([0x06, 0xB0], [-1, 0xB0, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1])], a =>
        a[0]! is var r && r[15] == 1 ? null : (Math.Min((int)r[6], 8) * 100 / 8, r[15] == 2));

    private static readonly HeadsetProtocol Arctis1 = new(0xFF43, null,
        [new([0x06, 0x12], [0x06, 0x12, -1, -1])], a => a[0]! is var r && r[2] == 1 ? null : (r[3], false));

    /// <summary>These do not say when they are off; 0 % is what is left then.</summary>
    private static readonly HeadsetProtocol Arctis7 = new(0xFF43, null,
        [new([0x06, 0x18], [0x06, 0x18, -1])], a => a[0]![2] == 0 ? null : (a[0]![2], false));

    private static readonly HeadsetProtocol Cloud2 = new(0xFF90, null,
        [
            new([0x06, 0xFF, 0xBB, 0x02], [0x06, 0xFF, 0xBB, 0x02, -1, -1, -1, -1]),
            new([0x06, 0xFF, 0xBB, 0x03], [0x06, 0xFF, 0xBB, 0x03, -1]),
        ],
        a => a[0]![7] == 0 ? null : (a[0]![7], a[1]?[4] == 1));

    private static HeadsetQuery Cloud3Query(byte what) =>
        new([0x0C, 0x02, 0x03, 0x01, 0x00, what], [0x0C, -1, -1, 0x01, -1, what, -1]);

    private static readonly HeadsetProtocol Cloud3S = new(0x01C0, null, [Cloud3Query(0x02), Cloud3Query(0x06), Cloud3Query(0x48)],
        a => a[0]![6] != 2 || a[1] is not { } level ? null : (level[6], a[2]?[6] == 1));

    private static HeadsetQuery AlphaQuery(byte what) => new([0x21, 0xBB, what], [0x21, 0xBB, what, -1]);

    /// <summary>The level is not reported while the headset charges.</summary>
    private static readonly HeadsetProtocol CloudAlpha = new(0, null, [AlphaQuery(0x03), AlphaQuery(0x0C), AlphaQuery(0x0B)],
        a => a[0]![3] == 1 || a[1]?[3] == 1 || a[2] is not { } level ? null : (level[3], false));

    private static readonly HeadsetProtocol CloudAlpha2 = new(0xFF13, null,
        [new([0x52, 0x01], [0x53, 0x01, -1]), new([0x50, 0x02], [0x51, 0x02, -1, -1])],
        a => a[0]![2] == 0 || a[1] is not { } level ? null : (level[2], level[3] == 1));

    /// <summary>Reports only a voltage, and none that says anything about the level while it charges.</summary>
    private static readonly HeadsetProtocol CloudFlight = new(0, null, [new([0x21, 0xFF, 0x05], [0x21, 0xFF, 0x05, -1, -1])],
        a => (a[0]![3] << 8 | a[0]![4]) is var mv && mv is 0 or > 0x100B ? null : (HidPp.VoltageToPercent(mv), false));

    private static readonly HeadsetProtocol CorsairVoid = new(0xFFC5, null, [new([0xC9, 0x64], [0x64, -1, -1, -1, -1])],
        a => a[0]![4] is 1 or 2 or 4 or 5 ? (a[0]![2] & 0x7F /* bit 7: microphone up */, a[0]![4] is 4 or 5) : null);

    public static IReadOnlyList<HeadsetModel> Models { get; } =
    [
        .. Many(SteelSeriesVendor, "Arctis Nova 7", Nova7Steps, 0x2202, 0x223A, 0x227A),
        .. Many(SteelSeriesVendor, "Arctis Nova 7", Nova7Percent, 0x22A1, 0x227E, 0x22A9),
        .. Many(SteelSeriesVendor, "Arctis Nova 7X", Nova7Steps, 0x2206, 0x22A4),
        .. Many(SteelSeriesVendor, "Arctis Nova 7X", Nova7Percent, 0x2258, 0x229E, 0x22AD, 0x22A5),
        .. Many(SteelSeriesVendor, "Arctis Nova 7P", Nova7Steps, 0x220A),
        .. Many(SteelSeriesVendor, "Arctis Nova 7P", Nova7Percent, 0x22A7, 0x2298),
        .. Many(SteelSeriesVendor, "Arctis Nova 5", Nova5, 0x2232),
        .. Many(SteelSeriesVendor, "Arctis Nova 5X", Nova5, 0x2253),
        .. Many(SteelSeriesVendor, "Arctis Nova 3P", Nova5, 0x2269),
        .. Many(SteelSeriesVendor, "Arctis Nova 3X", Nova5, 0x226D),
        .. Many(SteelSeriesVendor, "Arctis Nova Pro Wireless", NovaPro, 0x12E0, 0x12E5),
        .. Many(SteelSeriesVendor, "Arctis 1 Wireless", Arctis1, 0x12B3, 0x12B6),
        .. Many(SteelSeriesVendor, "Arctis 7X", Arctis1, 0x12D7),
        .. Many(SteelSeriesVendor, "Arctis 7P", Arctis1, 0x12D5),
        .. Many(SteelSeriesVendor, "Arctis 7", Arctis7, 0x1260, 0x12AD),
        .. Many(Hp, "HyperX Cloud II Wireless", Cloud2, 0x0696, 0x018B),
        .. Many(Hp, "HyperX Cloud III S Wireless", Cloud3S, 0x02CC),
        .. Many(Hp, "HyperX Cloud Alpha Wireless", CloudAlpha, 0x098D),
        .. Many(Hp, "HyperX Cloud Alpha 2 Wireless", CloudAlpha2, 0x08BE),
        .. Many(Kingston, "HyperX Cloud Flight", CloudFlight, 0x16C4, 0x1723),
        .. Many(Corsair, "Corsair Void", CorsairVoid,
            0x1B1C, 0x1B27, 0x0A14, 0x0A16, 0x0A17, 0x0A1D, 0x0A1A, 0x1B2A, 0x1B23, 0x1B29,
            0x0A55, 0x0A51, 0x0A52, 0x0A38, 0x0A4F, 0x0A2B, 0x0A75, 0x0A56),
    ];

    private static IEnumerable<HeadsetModel> Many(int vendor, string name, HeadsetProtocol protocol, params int[] products) =>
        products.Select(p => new HeadsetModel(vendor, p, name, protocol));

    private static readonly Dictionary<(int, int), HeadsetModel> ById = Models.ToDictionary(m => (m.Vendor, m.Product));

    /// <summary>The known headset behind a HID device path, or null.</summary>
    public static HeadsetModel? Find(string path) =>
        UsbIds.Parse(path) is { } id && ById.TryGetValue(id, out var model)
        && (model.Protocol.Interface is not { } mi || path.Contains(mi, StringComparison.OrdinalIgnoreCase))
            ? model
            : null;

    /// <summary>The battery from the answers (same order as the queries), or null when it is off or implausible.</summary>
    public static PeripheralBattery? Read(HeadsetModel model, byte[]?[] answers) =>
        answers.Length > 0 && answers[0] is not null && model.Protocol.Parse(answers) is { Percent: >= 0 and <= 100 } b
            ? new PeripheralBattery(model.Name, PeripheralKind.Headset, b.Percent, b.Charging,
                IsEstimate: model.Protocol == CloudFlight, DropWhenSilent: true)
            : null;
}

/// <summary>USB vendor and product id in a HID path such as "\\?\hid#vid_1038&amp;pid_2202&amp;mi_03#…".</summary>
public static class UsbIds
{
    public static (int Vendor, int Product)? Parse(string path) =>
        Hex(path, "vid_") is { } v && Hex(path, "pid_") is { } p ? (v, p) : null;

    private static int? Hex(string path, string tag)
    {
        var i = path.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        return i >= 0 && i + 8 <= path.Length
            && int.TryParse(path.AsSpan(i + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out var id)
                ? id
                : null;
    }
}
