namespace NexaDock.Core.Devices;

/// <summary>Puts the readings of all sources together without showing one device twice.</summary>
public static class PeripheralMerge
{
    /// <param name="direct">Read from the devices themselves (receivers, dongles, AirPods).</param>
    /// <param name="bluetooth">What Windows knows about connected Bluetooth devices.</param>
    /// <param name="controllers">Xbox-compatible controllers; Windows lists the Bluetooth ones here as well.</param>
    public static IReadOnlyList<PeripheralBattery> Merge(IReadOnlyList<PeripheralBattery> direct,
        IReadOnlyList<PeripheralBattery> bluetooth, IReadOnlyList<PeripheralBattery> controllers)
    {
        var extra = bluetooth.Where(b => !direct.Any(d => IsSame(d, b))).ToList();
        var pads = controllers.Skip(extra.Count(b => b.Kind == PeripheralKind.Controller));
        return HidPp.Distinct(direct.Concat(extra).Concat(pads));
    }

    /// <summary>The names differ by source ("MX Master 3" and "Wireless Mouse MX Master 3"); AirPods carry the owner's name.</summary>
    private static bool IsSame(PeripheralBattery direct, PeripheralBattery bluetooth) =>
        direct.Name.Contains(bluetooth.Name, StringComparison.OrdinalIgnoreCase)
        || bluetooth.Name.Contains(direct.Name, StringComparison.OrdinalIgnoreCase)
        || (direct.Kind == PeripheralKind.Earbuds && bluetooth.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase));
}
