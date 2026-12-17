namespace NexaDock.Core.Devices;

/// <summary>
/// Apple AirPods battery from the Bluetooth LE "proximity pairing" broadcast they send for nearby
/// iPhones (manufacturer 0x004C, message type 0x07). The battery part is not encrypted: one nibble
/// per earbud and one for the case, 0–10 in 10 % steps, 15 = unknown. Layout as used by the
/// open-source OpenPods and AirPodsDesktop projects.
/// </summary>
public static class AirPods
{
    public const ushort AppleCompanyId = 0x004C;
    private const byte ProximityPairing = 0x07;
    private const int Unknown = 15;

    /// <summary>Supported models by the model code in the broadcast. Others are ignored.</summary>
    public static IReadOnlyDictionary<int, string> Models { get; } = new Dictionary<int, string>
    {
        [0x0220] = "AirPods",
        [0x0F20] = "AirPods (2nd gen)",
        [0x1320] = "AirPods (3rd gen)",
        [0x0E20] = "AirPods Pro",
        [0x1420] = "AirPods Pro 2",
        [0x2420] = "AirPods Pro 2",
    };

    /// <summary>The earbuds' battery from Apple manufacturer data (without the company id), or null.</summary>
    public static PeripheralBattery? Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length < 9 || d[0] != ProximityPairing || !Models.TryGetValue((d[3] << 8) | d[4], out var name))
        {
            return null;
        }

        // Which earbud is in which nibble depends on which one is the primary.
        var flipped = (d[5] & 0x20) == 0;
        int high = d[6] >> 4, low = d[6] & 0x0F, flags = d[7] >> 4;
        var left = flipped ? high : low;
        var right = flipped ? low : high;
        var leftCharging = (flags & (flipped ? 0b10 : 0b01)) != 0;
        var rightCharging = (flags & (flipped ? 0b01 : 0b10)) != 0;

        var parts = new List<BatteryPart>();
        Add(parts, "left", left, leftCharging);
        Add(parts, "right", right, rightCharging);
        var earbuds = parts.ToList();
        Add(parts, "case", d[7] & 0x0F, (flags & 0b100) != 0);

        if (earbuds.Count == 0)
        {
            return null;
        }

        return new PeripheralBattery(name, PeripheralKind.Earbuds, earbuds.Min(p => p.Percent), earbuds.Any(p => p.IsCharging),
            IsEstimate: false, Parts: parts, DropWhenSilent: true);
    }

    private static void Add(List<BatteryPart> parts, string key, int level, bool charging)
    {
        if (level != Unknown)
        {
            parts.Add(new BatteryPart(key, Math.Min(level, 10) * 10, charging));
        }
    }
}
