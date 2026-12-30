using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Devices;

namespace NexaDock.Windows.Services;

/// <summary>
/// Battery of the gaming headsets in <see cref="Headsets"/>, read from their USB dongles. Status
/// requests only; a dongle whose headset is off says so or does not answer, and is skipped.
/// </summary>
public sealed class HeadsetBatteryService(ILogger<HeadsetBatteryService> logger) : IPeripheralBatteryService
{
    private const int ReplyTimeoutMs = 400;

    private readonly Lock _gate = new();

    public IReadOnlyList<PeripheralBattery> Read()
    {
        lock (_gate)
        {
            var results = new List<PeripheralBattery>();
            try
            {
                var found = HidDevices.Enumerate(path => Headsets.Find(path) is not null).GroupBy(h => Headsets.Find(h.Path)!);
                foreach (var headset in found)
                {
                    foreach (var hid in headset)
                    {
                        if (Ask(headset.Key, hid) is { } battery)
                        {
                            results.Add(battery);
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Reading headset batteries failed.");
            }

            return results;
        }
    }

    private static PeripheralBattery? Ask(HeadsetModel model, HidInterface hid)
    {
        var protocol = model.Protocol;
        if ((protocol.UsagePage != 0 && hid.UsagePage != protocol.UsagePage)
            || protocol.Queries.Any(q => q.Request.Length > hid.OutputLength))
        {
            return null;
        }

        using var fs = HidDevices.Open(hid.Path);
        if (fs is null)
        {
            return null;
        }

        var answers = new byte[]?[protocol.Queries.Length];
        for (var i = 0; i < answers.Length; i++)
        {
            var query = protocol.Queries[i];
            answers[i] = HidDevices.Transact(fs, query.Report(hid.OutputLength), hid.InputLength, ReplyTimeoutMs,
                (r, n) => query.IsReply(r.AsSpan(0, n)) ? true : null);
            if (answers[0] is null)
            {
                return null; // not this interface, or nobody there
            }
        }

        return Headsets.Read(model, answers);
    }
}

/// <summary>Battery of Razer wireless mice over their receiver or cable, without Razer Synapse.</summary>
public sealed class RazerBatteryService(ILogger<RazerBatteryService> logger) : IPeripheralBatteryService
{
    private const int Attempts = 6;
    private const int WaitMs = 60; // the slowest receivers in OpenRazer need about this long

    private readonly Lock _gate = new();

    public IReadOnlyList<PeripheralBattery> Read()
    {
        lock (_gate)
        {
            var results = new List<PeripheralBattery>();
            try
            {
                var mice = HidDevices.Enumerate(path => Find(path) is not null)
                    .Where(h => h.FeatureLength == Razer.ReportLength)
                    .GroupBy(h => UsbIds.Parse(h.Path)!.Value.Product);
                foreach (var mouse in mice)
                {
                    foreach (var hid in mouse)
                    {
                        if (Ask(hid) is { } battery)
                        {
                            results.Add(battery);
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Reading Razer batteries failed.");
            }

            return results;
        }
    }

    private static (string Name, byte Transaction)? Find(string path) =>
        path.Contains(Razer.VendorTag, StringComparison.OrdinalIgnoreCase)
        && UsbIds.Parse(path) is { } id && Razer.Mice.TryGetValue(id.Product, out var mouse) ? mouse : null;

    private static PeripheralBattery? Ask(HidInterface hid)
    {
        var (name, transaction) = Find(hid.Path)!.Value;
        using var device = HidDevices.OpenForFeatures(hid.Path);
        if (device is null || Exchange(device, transaction, Razer.Level) is not { } level)
        {
            return null;
        }

        return Razer.Parse(name, level, Exchange(device, transaction, Razer.ChargingState) ?? []);
    }

    private static byte[]? Exchange(Microsoft.Win32.SafeHandles.SafeFileHandle device, byte transaction, byte command)
    {
        if (!HidDevices.SetFeature(device, Razer.Request(transaction, command)))
        {
            return null;
        }

        for (var i = 0; i < Attempts; i++)
        {
            Thread.Sleep(WaitMs);
            var reply = new byte[Razer.ReportLength];
            if (!HidDevices.GetFeature(device, reply))
            {
                return null;
            }

            if (Razer.IsAnswer(reply, command) is { } done)
            {
                return done ? reply : null;
            }
        }

        return null;
    }
}
