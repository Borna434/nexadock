using System;
using System.IO;
using System.Runtime.InteropServices;
using NexaDock.Core.Abstractions;
using static NexaDock.Windows.Interop.NativeMethods;

namespace NexaDock.Windows.Services;

/// <summary>
/// The program a Start entry or .lnk shortcut runs, read from the shell's link properties.
/// Squirrel's "Update.exe --processStart Discord.exe" is resolved to the app's own launcher.
/// </summary>
public static class ShellItemLink
{
    private static Guid _propertyStoreIid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static PROPERTYKEY _targetKey = new() { fmtid = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), pid = 2 };
    private static PROPERTYKEY _argumentsKey = new() { fmtid = new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"), pid = 100 };

    public static string? GetExecutable(string parsingName)
    {
        IPropertyStore? store = null;
        try
        {
            if (SHGetPropertyStoreFromParsingName(parsingName, IntPtr.Zero, 0, ref _propertyStoreIid, out store) != 0 || store is null)
            {
                return null;
            }

            var target = Read(store, ref _targetKey);
            if (string.IsNullOrWhiteSpace(target) || !Path.IsPathFullyQualified(target))
            {
                return null;
            }

            return ShortcutIdentity.ResolveSquirrel(target, Read(store, ref _argumentsKey));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (store is not null)
            {
                NexaDock.Windows.Interop.ComRelease.Release(store);
            }
        }
    }

    private static string? Read(IPropertyStore store, ref PROPERTYKEY key)
    {
        if (store.GetValue(ref key, out var pv) != 0)
        {
            return null;
        }

        try
        {
            return pv.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv.pointerValue) : null;
        }
        finally
        {
            PropVariantClear(ref pv);
        }
    }
}
