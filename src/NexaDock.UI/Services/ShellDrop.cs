using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using NexaDock.UI.Widgets;

namespace NexaDock.UI.Services;

/// <summary>
/// Reads what was dragged onto the bar: files (desktop shortcuts, .exe) and shell items, which is
/// what the Start menu hands over when an app is dragged out of it.
/// </summary>
public static class ShellDrop
{
    private const string ShellIdListFormat = "Shell IDList Array";
    private const string AppsFolderClsid = "{4234d49b-0245-4df3-b780-3893943456e1}";
    private const uint SigdnNormalDisplay = 0x00000000;
    private const uint SigdnDesktopAbsoluteParsing = 0x80028000;

    public static bool HasContent(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(ShellIdListFormat);

    public static IReadOnlyList<DroppedApp> Read(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            return files.Select(f => new DroppedApp(f, null)).ToList();
        }

        try
        {
            return data.GetData(ShellIdListFormat) is MemoryStream stream ? ReadIdList(stream.ToArray()) : [];
        }
        catch (Exception ex) when (ex is COMException or ExternalException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>CIDA: item count, then offsets of the parent folder and of each child item.</summary>
    private static List<DroppedApp> ReadIdList(byte[] bytes)
    {
        var result = new List<DroppedApp>();
        if (bytes.Length < 8)
        {
            return result;
        }

        var count = BitConverter.ToUInt32(bytes, 0);
        if (count == 0 || count > 64 || bytes.Length < 4 + (count + 1) * 4)
        {
            return result;
        }

        var block = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, block, bytes.Length);
            var parent = block + (int)BitConverter.ToUInt32(bytes, 4);
            for (var i = 1; i <= count; i++)
            {
                var child = block + (int)BitConverter.ToUInt32(bytes, 4 + i * 4);
                var full = ILCombine(parent, child);
                if (full == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    if (ToTarget(Name(full, SigdnDesktopAbsoluteParsing), ParentName(full)) is { } target)
                    {
                        result.Add(new DroppedApp(target, Name(full, SigdnNormalDisplay)));
                    }
                }
                finally
                {
                    ILFree(full);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(block);
        }

        return result;
    }

    /// <summary>
    /// A file path stays as is. A Start entry's parsing name is its bare app ID
    /// ("com.squirrel.Discord.Discord"), recognised by its parent, the Applications folder; it
    /// becomes "shell:AppsFolder\…".
    /// </summary>
    internal static string? ToTarget(string? parsingName, string? parentParsingName)
    {
        if (string.IsNullOrWhiteSpace(parsingName))
        {
            return null;
        }

        if (Path.IsPathFullyQualified(parsingName))
        {
            return parsingName;
        }

        return parentParsingName?.Contains(AppsFolderClsid, StringComparison.OrdinalIgnoreCase) == true
            ? @"shell:AppsFolder\" + parsingName
            : null;
    }

    private static string? ParentName(IntPtr pidl)
    {
        var parent = ILClone(pidl);
        if (parent == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return ILRemoveLastID(parent) ? Name(parent, SigdnDesktopAbsoluteParsing) : null;
        }
        finally
        {
            ILFree(parent);
        }
    }

    private static string? Name(IntPtr pidl, uint sigdn)
    {
        if (SHGetNameFromIDList(pidl, sigdn, out var ptr) != 0 || ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    [DllImport("shell32.dll")]
    private static extern IntPtr ILCombine(IntPtr pidl1, IntPtr pidl2);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    [DllImport("shell32.dll")]
    private static extern IntPtr ILClone(IntPtr pidl);

    [DllImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ILRemoveLastID(IntPtr pidl);

    [DllImport("shell32.dll")]
    private static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdnName, out IntPtr ppszName);
}
