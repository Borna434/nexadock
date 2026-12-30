using System.Globalization;

namespace NexaDock.Core.Devices;

/// <summary>
/// Turns Windows' "GPU Engine" counters into one number per app, the way Task Manager does. Windows
/// has one counter per process and engine, named
/// <c>pid_1234_luid_0x00000000_0x0000D1B3_phys_0_eng_3_engtype_VideoDecode</c>.
/// </summary>
public static class GpuEngines
{
    /// <summary>Below this an app only keeps a window on screen; listing it would be noise.</summary>
    public const double MinimumPercent = 0.05;

    public readonly record struct Engine(int ProcessId, string Card, string Id);

    public static Engine? Parse(string instance)
    {
        var parts = instance.Split('_');
        if (parts.Length < 9 || parts[0] != "pid" || parts[2] != "luid" || parts[5] != "phys" || parts[7] != "eng"
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
        {
            return null;
        }

        return new Engine(pid, $"{parts[3]}_{parts[4]}", $"{parts[6]}_{parts[8]}");
    }

    /// <summary>The name Windows gives a card in these counters.</summary>
    public static string Card(int high, uint low) => string.Create(CultureInfo.InvariantCulture, $"0x{high:X8}_0x{low:X8}");

    /// <summary>
    /// Busiest apps first. An app's processes add up on each engine (3D, video, copy, …), and its
    /// busiest engine counts, so the numbers fit the card's own load.
    /// </summary>
    /// <param name="card">Only this card (<see cref="Card"/>); null counts every card.</param>
    /// <param name="nameOf">The app a process belongs to; null when it has ended.</param>
    public static IReadOnlyList<(string Name, double Percent)> Top(
        IEnumerable<(string Instance, double Percent)> counters, string? card, Func<int, string?> nameOf, int count)
    {
        var names = new Dictionary<int, string?>();
        var engines = new Dictionary<(string Name, string Engine), double>();
        foreach (var (instance, percent) in counters)
        {
            if (!(percent > 0) || Parse(instance) is not { } e || (card is not null && !string.Equals(e.Card, card, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!names.TryGetValue(e.ProcessId, out var name))
            {
                names[e.ProcessId] = name = nameOf(e.ProcessId);
            }

            if (name is not null)
            {
                var key = (name.ToUpperInvariant(), $"{e.Card}_{e.Id}");
                engines[key] = engines.GetValueOrDefault(key) + percent;
            }
        }

        return engines
            .GroupBy(x => x.Key.Name)
            .Select(g => (Key: g.Key, Percent: Math.Min(100, g.Max(x => x.Value))))
            .Where(x => x.Percent >= MinimumPercent)
            .OrderByDescending(x => x.Percent)
            .Take(count)
            .Select(x => (names.Values.First(n => string.Equals(n, x.Key, StringComparison.OrdinalIgnoreCase))!, x.Percent))
            .ToList();
    }
}
