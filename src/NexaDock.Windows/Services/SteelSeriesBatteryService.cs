using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Devices;

namespace NexaDock.Windows.Services;

/// <summary>
/// Battery of SteelSeries Arctis 7+ family headsets, read from their USB dongle without
/// SteelSeries GG. One short request per read; a headset that is off reports so and is skipped.
/// </summary>
public sealed class SteelSeriesBatteryService : IPeripheralBatteryService
{
    private const int ReplyTimeoutMs = 400;

    private readonly ILogger<SteelSeriesBatteryService> _logger;
    private readonly object _gate = new();

    public SteelSeriesBatteryService(ILogger<SteelSeriesBatteryService> logger) => _logger = logger;

    public IReadOnlyList<PeripheralBattery> Read()
    {
        lock (_gate)
        {
            var results = new List<PeripheralBattery>();
            try
            {
                foreach (var hid in HidDevices.Enumerate(SteelSeries.VendorTag).Where(h => h.UsagePage == SteelSeries.UsagePage && h.OutputLength > 0))
                {
                    if (SteelSeries.ProductId(hid.Path) is not { } pid || !SteelSeries.Headsets.TryGetValue(pid, out var name))
                    {
                        continue;
                    }

                    using var fs = HidDevices.Open(hid.Path);
                    if (fs is null)
                    {
                        continue;
                    }

                    var reply = HidDevices.Transact(fs, SteelSeries.Request(hid.OutputLength), hid.InputLength, ReplyTimeoutMs,
                        (r, n) => SteelSeries.IsReply(r.AsSpan(0, n)) ? true : null);
                    if (reply is not null && SteelSeries.Parse(name, reply) is { } battery)
                    {
                        results.Add(battery);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Reading SteelSeries batteries failed.");
            }

            return results;
        }
    }
}

/// <summary>Every peripheral battery reader together, mouse first.</summary>
public sealed class PeripheralBatteries(LogitechBatteryService logitech, SteelSeriesBatteryService steelSeries, AirPodsBatteryService airPods) : IPeripheralBatteryService
{
    public IReadOnlyList<PeripheralBattery> Read()
    {
        // The AirPods listen for a few seconds: run that alongside the USB reads.
        var air = System.Threading.Tasks.Task.Run(airPods.Read);
        var usb = logitech.Read().Concat(steelSeries.Read()).ToList();
        return HidPp.Distinct(usb.Concat(air.GetAwaiter().GetResult()));
    }
}
