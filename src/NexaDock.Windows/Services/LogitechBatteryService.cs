using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Devices;

namespace NexaDock.Windows.Services;

/// <summary>
/// Battery of Logitech wireless mice, keyboards and headsets, read straight from the device over
/// HID++ 2.0 (through a LIGHTSPEED/Unifying/Bolt receiver or the USB cable). No Logitech software
/// is needed. Found devices are remembered, so a normal read is one short request per device;
/// the full scan of receivers runs only while a device is silent or none is known, and now and then
/// for one that slept through the last scan.
/// </summary>
public sealed class LogitechBatteryService : IPeripheralBatteryService
{
    private const int ReplyTimeoutMs = 300;
    private static readonly TimeSpan RescanEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LookForOthersEvery = TimeSpan.FromMinutes(10);

    private readonly ILogger<LogitechBatteryService> _logger;
    private readonly object _gate = new();
    private List<Endpoint> _known = [];
    private DateTime _lastScan = DateTime.MinValue;

    public LogitechBatteryService(ILogger<LogitechBatteryService> logger) => _logger = logger;

    private sealed record Endpoint(string Path, byte Device, string Name, PeripheralKind Kind, ushort Feature, byte FeatureIndex);

    public IReadOnlyList<PeripheralBattery> Read()
    {
        lock (_gate)
        {
            try
            {
                var results = new List<PeripheralBattery>();
                var silent = new List<Endpoint>();
                foreach (var e in _known)
                {
                    if (ReadBattery(e) is { } b)
                    {
                        results.Add(b);
                    }
                    else
                    {
                        silent.Add(e);
                    }
                }

                var wait = silent.Count > 0 || results.Count == 0 ? RescanEvery : LookForOthersEvery;
                if (DateTime.UtcNow - _lastScan > wait)
                {
                    _lastScan = DateTime.UtcNow;
                    var answered = _known.Except(silent).ToList();
                    var found = Scan().Where(f => !answered.Any(a => IsSame(a, f))).ToList();
                    var asleep = silent.Where(s => !found.Any(f => IsSame(s, f)) && IsConnected(s));
                    _known = [.. answered, .. found, .. asleep];
                    foreach (var e in found)
                    {
                        if (ReadBattery(e) is { } b)
                        {
                            results.Add(b);
                        }
                    }
                }

                return HidPp.Distinct(results);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Reading Logitech batteries failed.");
                return [];
            }
        }
    }

    private static bool IsSame(Endpoint a, Endpoint b) => a.Path == b.Path && a.Device == b.Device;

    /// <summary>Whether its receiver or cable is still plugged in.</summary>
    private static bool IsConnected(Endpoint e)
    {
        using var fs = HidDevices.Open(e.Path);
        return fs is not null;
    }

    private PeripheralBattery? ReadBattery(Endpoint e)
    {
        using var fs = HidDevices.Open(e.Path);
        if (fs is null)
        {
            return null;
        }

        var func = e.Feature == HidPp.FeatureUnifiedBattery ? (byte)1 : (byte)0;
        if (Transact(fs, HidPp.Request(e.Device, e.FeatureIndex, func)) is not { } reply)
        {
            return null;
        }

        var (percent, charging) = e.Feature switch
        {
            HidPp.FeatureUnifiedBattery => HidPp.ParseUnified(reply),
            HidPp.FeatureBatteryStatus => HidPp.ParseStatus(reply),
            _ => HidPp.ParseVoltage(reply),
        };
        return new PeripheralBattery(e.Name, e.Kind, percent, charging, e.Feature == HidPp.FeatureBatteryVoltage);
    }

    private List<Endpoint> Scan()
    {
        var found = new List<Endpoint>();
        foreach (var hid in HidDevices.Enumerate("vid_046d"))
        {
            // HID++ long reports live on the vendor collection 0xFF00 / usage 2.
            if (hid.UsagePage != 0xFF00 || hid.Usage != 0x02 || hid.OutputLength != HidPp.LongReportLength)
            {
                continue;
            }

            using var fs = HidDevices.Open(hid.Path);
            if (fs is null)
            {
                continue;
            }

            // A device on its cable answers at 0xFF (and at every other index too): stop there.
            if (Probe(fs, hid.Path, HidPp.DirectIndex) is { } direct)
            {
                found.Add(direct);
                continue;
            }

            for (byte device = 1; device <= 6; device++)
            {
                if (Probe(fs, hid.Path, device) is { } e)
                {
                    found.Add(e);
                }
            }
        }

        _logger.LogDebug("Logitech battery scan found {Count} device(s).", found.Count);
        return found;
    }

    private static Endpoint? Probe(FileStream fs, string path, byte device)
    {
        // Root.getProtocolVersion: only HID++ 2.0+ devices answer.
        if (Transact(fs, HidPp.Request(device, 0, 1, 0, 0, 0x5A)) is null)
        {
            return null;
        }

        byte? Feature(ushort id) =>
            Transact(fs, HidPp.Request(device, 0, 0, (byte)(id >> 8), (byte)id)) is { } r && r[4] != 0 ? r[4] : null;

        ushort battery;
        byte? index;
        if ((index = Feature(HidPp.FeatureUnifiedBattery)) is not null)
        {
            battery = HidPp.FeatureUnifiedBattery;
        }
        else if ((index = Feature(HidPp.FeatureBatteryStatus)) is not null)
        {
            battery = HidPp.FeatureBatteryStatus;
        }
        else if ((index = Feature(HidPp.FeatureBatteryVoltage)) is not null)
        {
            battery = HidPp.FeatureBatteryVoltage;
        }
        else
        {
            return null;
        }

        var name = "Logitech";
        var kind = PeripheralKind.Other;
        if (Feature(HidPp.FeatureNameAndType) is { } nameIndex)
        {
            if (Transact(fs, HidPp.Request(device, nameIndex, 0)) is { } count)
            {
                var sb = new StringBuilder();
                int length = count[4];
                while (sb.Length < length && Transact(fs, HidPp.Request(device, nameIndex, 1, (byte)sb.Length)) is { } part)
                {
                    for (var i = 4; i < part.Length && sb.Length < length; i++)
                    {
                        sb.Append((char)part[i]);
                    }
                }

                if (sb.Length > 0)
                {
                    name = sb.ToString().Trim('\0', ' ');
                }
            }

            if (Transact(fs, HidPp.Request(device, nameIndex, 2)) is { } type)
            {
                kind = HidPp.KindFromType(type[4]);
            }
        }

        return new Endpoint(path, device, name, kind, battery, index.Value);
    }

    /// <summary>Sends a request and waits for its answer; null on error, timeout or no device.</summary>
    private static byte[]? Transact(FileStream fs, byte[] request) =>
        HidDevices.Transact(fs, request, HidPp.LongReportLength, ReplyTimeoutMs, (reply, n) => HidPp.Match(request, reply.AsSpan(0, n)) switch
        {
            HidPp.ReplyKind.Answer => true,
            HidPp.ReplyKind.Error => false,
            _ => null,
        });
}
