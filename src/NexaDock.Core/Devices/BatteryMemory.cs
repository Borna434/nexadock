using System.Text.Json;

namespace NexaDock.Core.Devices;

/// <param name="IsAsleep">The device did not answer this time; <see cref="Battery"/> is its last reading.</param>
public sealed record BatteryReading(PeripheralBattery Battery, DateTime ReadAt, bool IsAsleep);

/// <summary>
/// Remembers each device's last reading. A wireless mouse or keyboard sleeps when it is not used
/// and then does not answer, so it keeps its last reading (marked asleep) for days, also over a restart. A headset
/// that does not answer is off and earbuds are in their case, so those are dropped at once.
/// </summary>
public sealed class BatteryMemory
{
    /// <summary>Long enough for a weekend away from the PC.</summary>
    public static readonly TimeSpan KeepAsleep = TimeSpan.FromDays(3);

    private sealed record Saved(string Name, PeripheralKind Kind, int Percent, bool IsEstimate, DateTime ReadAt);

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
            if (!answered.Contains(name) && (entry.Battery.DropWhenSilent || now - entry.ReadAt > KeepAsleep))
            {
                _seen.Remove(name);
            }
        }

        Arrange(answered);
        return Readings;
    }

    /// <summary>The devices to remember over a restart; those that are off when they do not answer are left out.</summary>
    public string Save() => JsonSerializer.Serialize(_seen.Values.Where(e => !e.Battery.DropWhenSilent)
        .Select(e => new Saved(e.Battery.Name, e.Battery.Kind, e.Battery.Percent, e.Battery.IsEstimate, e.ReadAt)));

    /// <summary>Takes over what <see cref="Save"/> wrote. The devices count as asleep until they answer.</summary>
    public void Load(string? saved, DateTime now)
    {
        if (string.IsNullOrEmpty(saved))
        {
            return;
        }

        try
        {
            foreach (var s in JsonSerializer.Deserialize<List<Saved>>(saved) ?? [])
            {
                if (!string.IsNullOrWhiteSpace(s.Name) && s.Percent is >= 0 and <= 100 && s.ReadAt <= now && now - s.ReadAt <= KeepAsleep)
                {
                    _seen.TryAdd(s.Name, (new PeripheralBattery(s.Name, s.Kind, s.Percent, IsCharging: false, s.IsEstimate), s.ReadAt));
                }
            }
        }
        catch (JsonException)
        {
            // Unreadable: the devices are simply found again.
        }

        Arrange([]);
    }

    private void Arrange(HashSet<string> answered) =>
        Readings = _seen.Values
            .OrderBy(e => e.Battery.Kind switch { PeripheralKind.Mouse => 0, PeripheralKind.Headset => 1, PeripheralKind.Earbuds => 2, _ => 3 })
            .ThenBy(e => e.Battery.Name, StringComparer.OrdinalIgnoreCase)
            .Select(e => new BatteryReading(e.Battery, e.ReadAt, !answered.Contains(e.Battery.Name)))
            .ToList();
}
