using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Devices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace NexaDock.Windows.Services;

/// <summary>
/// Battery of any connected Bluetooth device whose level Windows knows (the percentage it shows in
/// Settings › Bluetooth &amp; devices). Nothing is sent to the devices: Windows keeps the level as
/// a property of the device. Devices that do not report one are left out.
/// </summary>
public sealed class BluetoothBatteryService(ILogger<BluetoothBatteryService> logger) : IPeripheralBatteryService
{
    public IReadOnlyList<PeripheralBattery> Read()
    {
        try
        {
            var levels = Levels();
            if (levels.Count == 0)
            {
                return []; // nothing reports a level: no need to ask who is connected
            }

            var results = new List<PeripheralBattery>();
            foreach (var (id, name, isLe) in Connected())
            {
                if (BluetoothIds.Address(id) is not { } address || string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var match = levels.FirstOrDefault(l => l.InstanceId.Contains(address, StringComparison.OrdinalIgnoreCase));
                if (match.InstanceId is not null && results.All(r => !string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    var kind = KindOf(id, isLe);
                    results.Add(new PeripheralBattery(name, kind, match.Percent, IsCharging: false, IsEstimate: false,
                        DropWhenSilent: kind is not (PeripheralKind.Mouse or PeripheralKind.Keyboard)));
                }
            }

            return results;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Reading Bluetooth batteries failed.");
            return [];
        }
    }

    private static IEnumerable<(string Id, string Name, bool IsLe)> Connected()
    {
        foreach (var isLe in new[] { false, true })
        {
            var selector = isLe
                ? BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)
                : BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            foreach (var d in DeviceInformation.FindAllAsync(selector).AsTask().GetAwaiter().GetResult())
            {
                yield return (d.Id, d.Name, isLe);
            }
        }
    }

    private static PeripheralKind KindOf(string id, bool isLe)
    {
        if (isLe)
        {
            using var le = BluetoothLEDevice.FromIdAsync(id).AsTask().GetAwaiter().GetResult();
            return le is null ? PeripheralKind.Other : BluetoothIds.KindFromAppearance(le.Appearance.Category, le.Appearance.SubCategory);
        }

        using var classic = BluetoothDevice.FromIdAsync(id).AsTask().GetAwaiter().GetResult();
        return classic is null ? PeripheralKind.Other : BluetoothIds.KindFromClass(classic.ClassOfDevice.RawValue);
    }

    /// <summary>Every present Bluetooth device node with a battery level.</summary>
    private static List<(string InstanceId, int Percent)> Levels()
    {
        var result = new List<(string, int)>();
        foreach (var enumerator in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM" })
        {
            var set = SetupDiGetClassDevs(IntPtr.Zero, enumerator, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
            if (set == IntPtr.Zero || set == new IntPtr(-1))
            {
                continue;
            }

            try
            {
                var buffer = new byte[8];
                var id = new char[512];
                for (var i = 0; ; i++)
                {
                    var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                    if (!SetupDiEnumDeviceInfo(set, i, ref info))
                    {
                        break;
                    }

                    if (SetupDiGetDeviceProperty(set, ref info, in BatteryLevel, out var type, buffer, buffer.Length, out _, 0)
                        && type == DEVPROP_TYPE_BYTE && buffer[0] <= 100
                        && SetupDiGetDeviceInstanceId(set, ref info, id, id.Length, out var length) && length > 1)
                    {
                        result.Add((new string(id, 0, length - 1), buffer[0]));
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
        }

        return result;
    }

    private const int DIGCF_PRESENT = 0x2;
    private const int DIGCF_ALLCLASSES = 0x4;
    private const int DEVPROP_TYPE_BYTE = 0x3;

    /// <summary>The property behind the percentage in Windows Settings (percent, one byte).</summary>
    private static readonly DEVPROPKEY BatteryLevel = new() { fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), pid = 2 };

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public int DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA data, in DEVPROPKEY key, out int type, byte[] buffer, int size, out int required, int flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInstanceIdW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA data, [Out] char[] id, int size, out int required);

    [DllImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
}

/// <summary>Xbox and compatible wireless controllers. Windows knows their battery in four steps only.</summary>
public sealed class ControllerBatteryService(ILogger<ControllerBatteryService> logger) : IPeripheralBatteryService
{
    public IReadOnlyList<PeripheralBattery> Read()
    {
        var results = new List<PeripheralBattery>();
        try
        {
            for (var slot = 0; slot < 4; slot++)
            {
                if (XInputGetBatteryInformation(slot, 0, out var info) == 0
                    && XboxController.Parse(results.Count + 1, info.Type, info.Level) is { } battery)
                {
                    results.Add(battery);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            logger.LogDebug(ex, "XInput is not available.");
        }

        return results;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_BATTERY_INFORMATION
    {
        public byte Type;
        public byte Level;
    }

    [DllImport("xinput1_4.dll")]
    private static extern int XInputGetBatteryInformation(int user, byte deviceType, out XINPUT_BATTERY_INFORMATION info);
}

/// <summary>Every peripheral battery reader together. One that fails or finds nothing does not affect the others.</summary>
public sealed class PeripheralBatteries(LogitechBatteryService logitech, SteelSeriesBatteryService steelSeries, HeadsetBatteryService headsets,
    RazerBatteryService razer, AirPodsBatteryService airPods, BluetoothBatteryService bluetooth, ControllerBatteryService controllers) : IPeripheralBatteryService
{
    public IReadOnlyList<PeripheralBattery> Read()
    {
        // The AirPods listen for a few seconds: run that alongside the others.
        var air = System.Threading.Tasks.Task.Run(airPods.Read);
        var direct = logitech.Read().Concat(steelSeries.Read()).Concat(headsets.Read()).Concat(razer.Read()).ToList();
        var known = bluetooth.Read();
        var pads = controllers.Read();
        direct.AddRange(air.GetAwaiter().GetResult());
        return PeripheralMerge.Merge(direct, known, pads);
    }
}
