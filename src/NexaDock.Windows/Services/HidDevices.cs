using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace NexaDock.Windows.Services;

/// <summary>A HID top-level collection: its path and report sizes.</summary>
internal sealed record HidInterface(string Path, ushort UsagePage, ushort Usage, int InputLength, int OutputLength, int FeatureLength = 0);

/// <summary>Plain Win32 HID access (SetupAPI + hid.dll), shared by the peripheral battery readers.</summary>
internal static class HidDevices
{
    /// <summary>HID collections whose path contains <paramref name="vendorTag"/> (e.g. "vid_046d").</summary>
    public static List<HidInterface> Enumerate(string vendorTag) =>
        Enumerate(path => path.Contains(vendorTag, StringComparison.OrdinalIgnoreCase));

    /// <summary>HID collections whose path passes <paramref name="wanted"/>; the others are not opened.</summary>
    public static List<HidInterface> Enumerate(Func<string, bool> wanted)
    {
        var result = new List<HidInterface>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == IntPtr.Zero || set == new IntPtr(-1))
        {
            return result;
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
                if (path is null || !wanted(path))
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
                if (ok)
                {
                    result.Add(new HidInterface(path, caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(detail);
            SetupDiDestroyDeviceInfoList(set);
        }

        return result;
    }

    /// <summary>Opens a collection for overlapped read/write; null if it cannot be opened.</summary>
    public static FileStream? Open(string path)
    {
        var h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid)
        {
            h.Dispose();
            return null;
        }

        return new FileStream(h, FileAccess.ReadWrite, 0, isAsync: true);
    }

    /// <summary>
    /// Writes <paramref name="request"/> and reads input reports until <paramref name="accept"/>
    /// returns true (answer) or false (error); null means "not ours, keep reading". Returns the
    /// accepted report, or null on error or timeout.
    /// </summary>
    public static byte[]? Transact(FileStream fs, byte[] request, int inputLength, int timeoutMs, Func<byte[], int, bool?> accept)
    {
        try
        {
            fs.Write(request);
            var deadline = Environment.TickCount64 + timeoutMs;
            while (true)
            {
                var left = deadline - Environment.TickCount64;
                if (left <= 0)
                {
                    return null;
                }

                var buffer = new byte[inputLength];
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(left));
                var n = fs.ReadAsync(buffer, cts.Token).AsTask().GetAwaiter().GetResult();
                switch (accept(buffer, n))
                {
                    case true:
                        return buffer;
                    case false:
                        return null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Opens a collection for feature reports only, which also works for mice (Windows keeps their input to itself).</summary>
    public static SafeFileHandle? OpenForFeatures(string path)
    {
        var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid)
        {
            h.Dispose();
            return null;
        }

        return h;
    }

    public static bool SetFeature(SafeFileHandle device, byte[] report) => HidD_SetFeature(device, report, report.Length);

    public static bool GetFeature(SafeFileHandle device, byte[] report) => HidD_GetFeature(device, report, report.Length);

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
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] report, int length);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle device, byte[] report, int length);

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
