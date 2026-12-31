using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NexaDock.Core;
using NexaDock.Infrastructure;
using NexaDock.Infrastructure.Logging;

namespace NexaDock.App;

/// <summary>Asks the running NexaDock to close, and writes into the log who asked: the signal itself can't carry that.</summary>
internal static class ExitRequest
{
    public static void Send(string from)
    {
        if (!EventWaitHandle.TryOpenExisting(ProductInfo.ExitEventName, out var signal))
        {
            return;
        }

        using (signal)
        {
            using var log = new FileLoggerProvider(AppPaths.LogPath);
            log.CreateLogger(typeof(ExitRequest).FullName!).LogInformation("Asking the running NexaDock to exit: {From}.", from);
            signal.Set();
        }
    }

    /// <summary>The program that started this process, e.g. "powershell"; its name only, never its command line.</summary>
    public static string ParentProcessName()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            var info = new IntPtr[6]; // PROCESS_BASIC_INFORMATION; the last field is the parent's id
            if (NtQueryInformationProcess(me.Handle, 0, info, info.Length * IntPtr.Size, out _) != 0)
            {
                return "an unknown program";
            }

            using var parent = Process.GetProcessById((int)info[5]);
            return parent.StartTime <= me.StartTime ? parent.ProcessName : "a program that has closed"; // the id was reused
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "a program that has closed";
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int informationClass, [Out] IntPtr[] information, int length, out int returned);
}
