using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Devices;

namespace NexaDock.Windows.Services;

/// <summary>Network byte counters, drive space and the Recycle Bin (all documented APIs).</summary>
public sealed class StorageNetworkMonitor : IStorageNetworkMonitor
{
    private readonly ILogger<StorageNetworkMonitor> _logger;

    public StorageNetworkMonitor(ILogger<StorageNetworkMonitor> logger) => _logger = logger;

    public NetworkTotals GetNetworkTotals() => NetworkCounters.Total(Adapters());

    /// <summary>One call for all adapters with 64-bit counters; .NET's own list hides which of them are filter layers.</summary>
    private static unsafe List<NetworkAdapter> Adapters()
    {
        var result = new List<NetworkAdapter>();
        if (GetIfTable2(out var table) != 0)
        {
            return result;
        }

        try
        {
            var count = *(int*)table;
            for (var i = 0; i < count; i++)
            {
                var row = (byte*)table + 8 + (long)i * IfRowSize;
                var flags = row[1152];
                result.Add(new NetworkAdapter(
                    new string((char*)(row + 28)),
                    IsUp: *(int*)(row + 1156) == 1,
                    IsHardware: (flags & 1) != 0,
                    IsFilter: (flags & 2) != 0,
                    IsLoopback: *(int*)(row + 1128) == 24,
                    Received: *(long*)(row + 1208),
                    Sent: *(long*)(row + 1280)));
            }
        }
        finally
        {
            FreeMibTable(table);
        }

        return result;
    }

    private const int IfRowSize = 1352; // MIB_IF_ROW2 (netioapi.h), 64-bit layout

    [DllImport("iphlpapi.dll")]
    private static extern int GetIfTable2(out IntPtr table);

    [DllImport("iphlpapi.dll")]
    private static extern void FreeMibTable(IntPtr table);

    public IReadOnlyList<DriveUsage> GetDrives()
    {
        var systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
        var list = new List<DriveUsage>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady)
                {
                    continue;
                }

                list.Add(new DriveUsage(
                    d.Name.TrimEnd('\\'),
                    string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel,
                    (ulong)d.AvailableFreeSpace,
                    (ulong)d.TotalSize,
                    string.Equals(d.Name, systemRoot, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return list.OrderByDescending(d => d.IsSystem).ThenBy(d => d.Name).ToList();
    }

    public RecycleBinState GetRecycleBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? new RecycleBinState(info.i64NumItems, info.i64Size) : new RecycleBinState(0, 0);
    }

    public void OpenRecycleBin() => Open("shell:RecycleBinFolder");

    public void OpenThisPc() => Open("shell:MyComputerFolder");

    public void EmptyRecycleBin()
    {
        // No SHERB_NOCONFIRMATION: Windows asks the user before anything is deleted.
        var hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0);
        if (hr != 0 && hr != unchecked((int)0x8000FFFF)) // E_UNEXPECTED = bin already empty
        {
            _logger.LogInformation("Empty Recycle Bin returned 0x{Hr:X8}.", hr);
        }
    }

    private void Open(string target)
    {
        try
        {
            Interop.NativeMethods.AllowSetForegroundWindow(Interop.NativeMethods.ASFW_ANY);
            Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not open {Target}.", target);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
