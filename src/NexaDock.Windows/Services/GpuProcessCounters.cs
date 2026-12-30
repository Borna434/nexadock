using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NexaDock.Windows.Services;

/// <summary>
/// Reads Windows' "GPU Engine" performance counters: what every process does on every engine of the
/// graphics card. Unlike asking each process, this also sees protected games and Windows itself
/// without administrator rights. Open only while the card is on screen.
/// </summary>
internal sealed class GpuProcessCounters : IDisposable
{
    private const uint FormatDouble = 0x200, NoCap100 = 0x8000, MoreData = 0x800007D2;

    private IntPtr _query;
    private readonly IntPtr _counter;

    public GpuProcessCounters()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0
            || PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) != 0)
        {
            Dispose();
            return;
        }

        PdhCollectQueryData(_query); // a percentage needs two readings
    }

    public bool IsAvailable => _query != IntPtr.Zero;

    /// <summary>Percent per process and engine since the previous call.</summary>
    public unsafe IReadOnlyList<(string Instance, double Percent)> Read()
    {
        if (!IsAvailable || PdhCollectQueryData(_query) != 0)
        {
            return [];
        }

        uint size = 0;
        if (PdhGetFormattedCounterArrayW(_counter, FormatDouble | NoCap100, ref size, out _, IntPtr.Zero) != MoreData)
        {
            return [];
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(_counter, FormatDouble | NoCap100, ref size, out var count, buffer) != 0)
            {
                return [];
            }

            var result = new List<(string, double)>();
            var items = (Item*)buffer;
            for (var i = 0; i < count; i++)
            {
                if (items[i].Status <= 1 && items[i].Value > 0) // valid or new data
                {
                    result.Add((new string(items[i].Name), items[i].Value));
                }
            }

            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            _ = PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W, 64-bit.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Item
    {
        public char* Name;
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
