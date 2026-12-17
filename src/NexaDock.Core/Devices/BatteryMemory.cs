namespace NexaDock.Core.Devices;

/// <param name="IsAsleep">The device did not answer this time; <see cref="Battery"/> is its last reading.</param>
public sealed record BatteryReading(PeripheralBattery Battery, DateTime ReadAt, bool IsAsleep);

/// <summary>
/// Remembers each device's last reading. A wireless mouse or keyboard sleeps when it is not used
/// and then does not answer, so it keeps its last reading (marked asleep) for a while. A headset
/// says itself when it is off, so a headset that does not answer is dropped at once.
/// </summary>
public sealed class BatteryMemory
{
    public static readonly TimeSpan KeepAsleep = TimeSpan.FromHours(6);

    private readonly Dictionary<string, (PeripheralBattery Battery, DateTime ReadAt)> _seen = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<BatteryReading> Readings { get; private set; } = [];

    public IReadOnlyList<BatteryReading> Update(IReadOnlyList<PeripheralBattery> fresh, DateTime now)
    {
        var answered = new HashSet<string>(fresh.Select(b => b.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var b in fresh)
        {
            _seen[b.Name] = (b, now);
        }

        foreach (var (name, entry) in _seen.ToList())
        {
            if (!answered.Contains(name) && (entry.Battery.Kind == PeripheralKind.Headset || now - entry.ReadAt > KeepAsleep))
            {
                _seen.Remove(name);
            }
        }

        Readings = _seen.Values
            .OrderBy(e => e.Battery.Kind == PeripheralKind.Mouse ? 0 : e.Battery.Kind == PeripheralKind.Headset ? 1 : 2)
            .ThenBy(e => e.Battery.Name, StringComparer.OrdinalIgnoreCase)
            .Select(e => new BatteryReading(e.Battery, e.ReadAt, !answered.Contains(e.Battery.Name)))
            .ToList();
        return Readings;
    }
}
