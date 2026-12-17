using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using NexaDock.Core.Devices;

namespace NexaDock.Windows.Services;

/// <summary>
/// Battery of Logitech wireless mice, keyboards and headsets, read straight from the device over
/// HID++ 2.0 (through a LIGHTSPEED/Unifying/Bolt receiver or the USB cable). No Logitech software
/// is needed. Found devices are remembered, so a normal read is one short request per device;
/// the full scan of receivers runs only while nothing is known.
/// </summary>
public sealed class LogitechBatteryService : IPeripheralBatteryService
{
    private const int ReplyTimeoutMs = 300;
    private static readonly TimeSpan RescanEvery = TimeSpan.FromSeconds(5);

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
                foreach (var e in _known)
                {
                    if (ReadBattery(e) is { } b)
                    {
                        results.Add(b);
                    }
                }

                if (results.Count == 0 && DateTime.UtcNow - _lastScan > RescanEvery)
                {
                    _lastScan = DateTime.UtcNow;
                    _known = Scan();
                    foreach (var e in _known)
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
                _logger.LogDebug(ex, "Reading peripheral batteries failed.");
                return [];
            }
        }
    }

    private PeripheralBattery? ReadBattery(Endpoint e)
    {
        using var fs = Open(e.Path);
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
        foreach (var path in HidPlusPlusInterfaces())
        {
            using var fs = Open(path);
            if (fs is null)
            {
                continue;
            }

            // A device on its cable answers at 0xFF (and at every other index too): stop there.
            if (Probe(fs, path, HidPp.DirectIndex) is { } direct)
            {
                found.Add(direct);
                continue;
            }

            for (byte device = 1; device <= 6; device++)
            {
                if (Probe(fs, path, device) is { } e)
                {
                    found.Add(e);
                }
            }
        }

        _logger.LogDebug("Peripheral battery scan found {Count} device(s).", found.Count);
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
    private static byte[]? Transact(FileStream fs, byte[] request)
    {
        try
        {
            fs.Write(request);
            var deadline = Environment.TickCount64 + ReplyTimeoutMs;
            while (true)
            {
                var left = deadline - Environment.TickCount64;
                if (left <= 0)
                {
                    return null;
                }

                var buffer = new byte[HidPp.LongReportLength];
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(left));
                var n = fs.ReadAsync(buffer, cts.Token).AsTask().GetAwaiter().GetResult();
                switch (HidPp.Match(request, buffer.AsSpan(0, n)))
                {
                    case HidPp.ReplyKind.Answer:
                        return buffer;
                    case HidPp.ReplyKind.Error:
                        return null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static FileStream? Open(string path)
    {
        var h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid)
        {
            h.Dispose();
            return null;
        }

        return new FileStream(h, FileAccess.ReadWrite, 0, isAsync: true);
    }

    /// <summary>Paths of Logitech HID collections for HID++ long reports (vendor page 0xFF00, usage 2).</summary>
    private static List<string> HidPlusPlusInterfaces()
    {
        var paths = new List<string>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == IntPtr.Zero || set == new IntPtr(-1))
        {
            return paths;
        }

        var detail = Marshal.AllocHGlobal(2048);
        try
        {
            for (var i = 0; ; i++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data))
                {
                    break;
                }

                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                if (!SetupDiGetDeviceInterfaceDetail(set, ref data, detail, 2048, out _, IntPtr.Zero))
                {
                    continue;
                }

                var path = Marshal.PtrToStringUni(detail + 4);
                if (path is null || !path.Contains("vid_046d", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (h.IsInvalid || !HidD_GetPreparsedData(h, out var preparsed))
                {
                    continue;
                }

                var caps = new HIDP_CAPS();
                var ok = HidP_GetCaps(preparsed, ref caps) == HIDP_STATUS_SUCCESS;
                HidD_FreePreparsedData(preparsed);
                if (ok && caps.UsagePage == 0xFF00 && caps.Usage == 0x02 && caps.OutputReportByteLength == HidPp.LongReportLength)
                {
                    paths.Add(path);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(detail);
            SetupDiDestroyDeviceInfoList(set);
        }

        return paths;
    }

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1;
    private const uint FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const int DIGCF_PRESENT = 0x2;
    private const int DIGCF_DEVICEINTERFACE = 0x10;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public fixed ushort Counts[10];
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid guid);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsed);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsed);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsed, ref HIDP_CAPS caps);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid classGuid, int index, ref SP_DEVICE_INTERFACE_DATA data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr info);

    [DllImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}
