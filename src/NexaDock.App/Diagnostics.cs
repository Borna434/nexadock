using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NexaDock.Core.Abstractions;
using NexaDock.Infrastructure.Diagnostics;

namespace NexaDock.App;

/// <summary>Crash files, the log and resource figures for Settings › About and the resource watch.</summary>
public sealed class Diagnostics : IDiagnostics
{
    public string? LatestCrash()
    {
        try
        {
            return CrashStore.Latest() is { } file ? File.ReadAllText(file.FullName) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public IReadOnlyList<string> ReadLog() => CrashStore.ReadLog();

    public ResourceUsage Resources()
    {
        using var process = Process.GetCurrentProcess();
        var handle = process.Handle;
        return new ResourceUsage(
            process.WorkingSet64,
            process.PrivateMemorySize64,
            GC.GetTotalMemory(forceFullCollection: false),
            process.HandleCount,
            (int)GetGuiResources(handle, GR_GDIOBJECTS),
            (int)GetGuiResources(handle, GR_USEROBJECTS),
            process.Threads.Count,
            DateTime.Now - process.StartTime);
    }

    private const uint GR_GDIOBJECTS = 0;
    private const uint GR_USEROBJECTS = 1;

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);
}
