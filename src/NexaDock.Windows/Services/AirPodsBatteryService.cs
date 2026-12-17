using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Devices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

namespace NexaDock.Windows.Services;

/// <summary>
/// AirPods battery from their Bluetooth LE broadcast, without Apple software. Only runs when an
/// AirPods device is paired with this PC. Each read listens passively for a few seconds (AirPods
/// broadcast about once a second while out of the case) and takes the strongest signal, so
/// someone else's AirPods nearby are not picked over your own.
/// </summary>
public sealed class AirPodsBatteryService : IPeripheralBatteryService
{
    private static readonly TimeSpan MaxListen = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AfterFirst = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan PairedCheckEvery = TimeSpan.FromMinutes(10);

    private readonly ILogger<AirPodsBatteryService> _logger;
    private readonly object _gate = new();
    private bool _paired;
    private DateTime _pairedCheckedAt = DateTime.MinValue;

    public AirPodsBatteryService(ILogger<AirPodsBatteryService> logger) => _logger = logger;

    public IReadOnlyList<PeripheralBattery> Read()
    {
        lock (_gate)
        {
            try
            {
                return HasPairedAirPods() && Listen() is { } b ? [b] : [];
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Reading AirPods battery failed.");
                return [];
            }
        }
    }

    private bool HasPairedAirPods()
    {
        if (DateTime.UtcNow - _pairedCheckedAt < PairedCheckEvery)
        {
            return _paired;
        }

        _pairedCheckedAt = DateTime.UtcNow;
        var paired = DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)).AsTask().GetAwaiter().GetResult();
        _paired = paired.Any(d => d.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase));
        return _paired;
    }

    private PeripheralBattery? Listen()
    {
        PeripheralBattery? best = null;
        short bestRssi = short.MinValue;
        var gate = new object();
        using var first = new ManualResetEventSlim();
        using var stopped = new ManualResetEventSlim();

        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
        watcher.Received += (_, e) =>
        {
            foreach (var m in e.Advertisement.ManufacturerData)
            {
                if (m.CompanyId == AirPods.AppleCompanyId && AirPods.Parse(m.Data.ToArray()) is { } b)
                {
                    lock (gate)
                    {
                        if (e.RawSignalStrengthInDBm > bestRssi)
                        {
                            (best, bestRssi) = (b, e.RawSignalStrengthInDBm);
                        }
                    }

                    first.Set();
                }
            }
        };
        watcher.Stopped += (_, _) => stopped.Set();

        watcher.Start();
        try
        {
            // Bluetooth off or no LE radio: the watcher stops at once with an error.
            var deadline = DateTime.UtcNow + MaxListen;
            if (WaitHandle.WaitAny([first.WaitHandle, stopped.WaitHandle], MaxListen) == 0)
            {
                var rest = deadline - DateTime.UtcNow;
                stopped.Wait(rest < AfterFirst ? (rest > TimeSpan.Zero ? rest : TimeSpan.Zero) : AfterFirst);
            }
        }
        finally
        {
            if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
            {
                watcher.Stop();
            }
        }

        lock (gate)
        {
            return best;
        }
    }
}
