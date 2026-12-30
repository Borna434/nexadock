using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Devices;

namespace NexaDock.Windows.Services;

/// <summary>
/// Load and temperature of the graphics card from the Windows graphics kernel, the same source
/// Task Manager uses: works for every vendor, without administrator rights or extra drivers.
/// The load is that of the busiest engine (3D, copy, video, …) since the previous call.
/// </summary>
public sealed class GpuMonitor(ILogger<GpuMonitor> logger) : IGpuMonitor
{
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1.5);

    private readonly Lock _gate = new();
    private Adapter? _adapter;
    private bool _searched;
    private long[] _lastRunning = [];
    private long _lastAt;
    private GpuSnapshot _last = GpuSnapshot.None;

    private sealed record Adapter(LUID Luid, int Nodes);

    public GpuSnapshot Sample()
    {
        lock (_gate)
        {
            var now = Environment.TickCount64;
            if (_lastAt != 0 && now - _lastAt < MinInterval.TotalMilliseconds)
            {
                return _last; // the bar on every display samples
            }

            try
            {
                if (_adapter is null && (!_searched || now - _lastAt > 60_000))
                {
                    _searched = true;
                    _adapter = FindAdapter();
                    _lastRunning = [];
                }

                _last = _adapter is null ? GpuSnapshot.None : Read(_adapter, now - _lastAt);
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                logger.LogDebug(ex, "The graphics kernel interface is not available.");
                _last = GpuSnapshot.None;
            }

            if (_adapter is not null || _lastAt == 0)
            {
                _lastAt = now;
            }

            return _last;
        }
    }

    private GpuSnapshot Read(Adapter adapter, long elapsedMs)
    {
        var running = new long[adapter.Nodes];
        for (var n = 0; n < adapter.Nodes; n++)
        {
            if (Statistics(adapter.Luid, StatisticsNode, n) is not { } time)
            {
                _adapter = null; // driver restarted or card removed: look again next time
                return GpuSnapshot.None;
            }

            running[n] = time;
        }

        double? load = null;
        if (_lastRunning.Length == running.Length && elapsedMs > 0)
        {
            load = GpuSnapshot.Load(_lastRunning, running, elapsedMs);
        }

        _lastRunning = running;
        return new GpuSnapshot(true, load, Temperature(adapter.Luid));
    }

    // ---- Busiest apps ------------------------------------------------------------------------

    private readonly Lock _processGate = new();
    private GpuProcessCounters? _processes;

    public IReadOnlyList<ProcessUsage> TopProcesses(int count)
    {
        lock (_processGate)
        {
            if (_processes is null)
            {
                _processes = new GpuProcessCounters();
                return []; // the first reading is only the starting point
            }

            var card = _adapter is { } a ? GpuEngines.Card(a.Luid.High, a.Luid.Low) : null;
            return GpuEngines.Top(_processes.Read(), card, AppName, count)
                .Select(x => new ProcessUsage(x.Name, x.Percent, $"{x.Percent:0.0}%"))
                .ToList();
        }
    }

    public void StopProcesses()
    {
        lock (_processGate)
        {
            _processes?.Dispose();
            _processes = null;
        }
    }

    private static string? AppName(int processId)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            return p.ProcessName.Equals("dwm", StringComparison.OrdinalIgnoreCase) ? "Desktop Window Manager" : SystemMonitor.Pretty(p.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // it has ended
        }
    }

    /// <summary>The hardware adapter with the most memory of its own: the card games run on.</summary>
    private static Adapter? FindAdapter()
    {
        var list = new D3DKMT_ENUMADAPTERS2();
        if (D3DKMTEnumAdapters2(ref list) != 0 || list.NumAdapters == 0)
        {
            return null;
        }

        var size = Marshal.SizeOf<D3DKMT_ADAPTERINFO>();
        var memory = Marshal.AllocHGlobal(size * list.NumAdapters);
        try
        {
            list.Adapters = memory;
            if (D3DKMTEnumAdapters2(ref list) != 0)
            {
                return null;
            }

            Adapter? best = null;
            ulong bestMemory = 0;
            for (var i = 0; i < list.NumAdapters; i++)
            {
                var info = Marshal.PtrToStructure<D3DKMT_ADAPTERINFO>(memory + i * size);
                try
                {
                    if (Query<uint>(info.Handle, AdapterType) is not { } type || (type & RenderSupported) == 0 || (type & SoftwareDevice) != 0)
                    {
                        continue;
                    }

                    var own = Query<D3DKMT_SEGMENTSIZEINFO>(info.Handle, SegmentSize)?.DedicatedVideoMemorySize ?? 0;
                    if ((best is null || own > bestMemory) && NodeCount(info.Luid) is > 0 and <= 64 and var nodes)
                    {
                        best = new Adapter(info.Luid, nodes);
                        bestMemory = own;
                    }
                }
                finally
                {
                    Close(info.Handle);
                }
            }

            return best;
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    private static double? Temperature(LUID luid)
    {
        var open = new D3DKMT_OPENADAPTERFROMLUID { Luid = luid };
        if (D3DKMTOpenAdapterFromLuid(ref open) != 0)
        {
            return null;
        }

        try
        {
            return GpuSnapshot.Celsius(Query<D3DKMT_ADAPTER_PERFDATA>(open.Handle, AdapterPerfData)?.Temperature ?? 0);
        }
        finally
        {
            Close(open.Handle);
        }
    }

    private static T? Query<T>(uint adapter, int type) where T : unmanaged
    {
        var size = Marshal.SizeOf<T>();
        var data = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(default(T), data, false);
            var query = new D3DKMT_QUERYADAPTERINFO { Adapter = adapter, Type = type, Data = data, DataSize = size };
            return D3DKMTQueryAdapterInfo(ref query) == 0 ? Marshal.PtrToStructure<T>(data) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    private static int? NodeCount(LUID luid) => Statistics(luid, StatisticsAdapter, 0) is { } r ? (int)(r >> 32) : null;

    /// <summary>First 8 bytes of the result: segment and node count for an adapter, running time (100 ns) for a node.</summary>
    private static unsafe long? Statistics(LUID luid, int type, int node)
    {
        var buffer = stackalloc byte[StatisticsSize];
        new Span<byte>(buffer, StatisticsSize).Clear();
        *(int*)buffer = type;
        *(LUID*)(buffer + 4) = luid;
        *(int*)(buffer + StatisticsQueryOffset) = node;
        return D3DKMTQueryStatistics(buffer) == 0 ? *(long*)(buffer + StatisticsResultOffset) : null;
    }

    private static void Close(uint adapter)
    {
        var close = new D3DKMT_CLOSEADAPTER { Handle = adapter };
        _ = D3DKMTCloseAdapter(ref close);
    }

    // d3dkmthk.h, 64-bit layout.
    private const int SegmentSize = 3, AdapterType = 15, AdapterPerfData = 62;
    private const uint RenderSupported = 1, SoftwareDevice = 4;
    private const int StatisticsAdapter = 0, StatisticsNode = 5;
    private const int StatisticsResultOffset = 24, StatisticsQueryOffset = 800, StatisticsSize = 1024; // the struct is 808 bytes

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct LUID
    {
        public uint Low;
        public int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ENUMADAPTERS2
    {
        public int NumAdapters;
        public IntPtr Adapters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTERINFO
    {
        public uint Handle;
        public LUID Luid;
        public uint Sources;
        public int PresentMoveRegionsPreferred;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_OPENADAPTERFROMLUID
    {
        public LUID Luid;
        public uint Handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_CLOSEADAPTER
    {
        public uint Handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_QUERYADAPTERINFO
    {
        public uint Adapter;
        public int Type;
        public IntPtr Data;
        public int DataSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_SEGMENTSIZEINFO
    {
        public ulong DedicatedVideoMemorySize;
        public ulong DedicatedSystemMemorySize;
        public ulong SharedSystemMemorySize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTER_PERFDATA
    {
        public uint PhysicalAdapterIndex;
        public ulong MemoryFrequency;
        public ulong MaxMemoryFrequency;
        public ulong MaxMemoryFrequencyOC;
        public ulong MemoryBandwidth;
        public ulong PCIEBandwidth;
        public uint FanRPM;
        public uint Power;
        public uint Temperature;
        public byte PowerStateOverride;
    }

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTEnumAdapters2(ref D3DKMT_ENUMADAPTERS2 data);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID data);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER data);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO data);

    [DllImport("gdi32.dll")]
    private static extern unsafe int D3DKMTQueryStatistics(void* data);
}
