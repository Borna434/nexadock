using NexaDock.Core.Abstractions;

namespace NexaDock.Core.Devices;

/// <param name="IsHardware">A real network card, not a VPN, a virtual switch or a software layer.</param>
/// <param name="IsFilter">A Windows filter layer (firewall, QoS) on top of another adapter; it repeats that adapter's traffic.</param>
public sealed record NetworkAdapter(string Name, bool IsUp, bool IsHardware, bool IsFilter, bool IsLoopback, long Received, long Sent);

/// <summary>
/// Adds up the traffic of a PC without counting it twice. Windows lists every filter layer of a
/// network card as an adapter of its own, with the same counters, and traffic through a VPN shows
/// up both there and on the card that carries it. So only real cards count; without any (some
/// virtual machines), the other adapters do.
/// </summary>
public static class NetworkCounters
{
    public static NetworkTotals Total(IEnumerable<NetworkAdapter> adapters)
    {
        var usable = adapters.Where(a => a is { IsUp: true, IsFilter: false, IsLoopback: false }).ToList();
        var counted = usable.Any(a => a.IsHardware) ? usable.Where(a => a.IsHardware).ToList() : usable;
        return new NetworkTotals(counted.Sum(a => a.Received), counted.Sum(a => a.Sent), string.Join(", ", counted.Select(a => a.Name)));
    }
}
