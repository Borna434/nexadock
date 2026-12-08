using System;
using System.Runtime.InteropServices;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;

namespace NexaDock.Windows.Services;

/// <summary>
/// Asks the desktop window (Progman) to paint itself, so the result is the wallpaper without the
/// windows that happen to be open. The full desktop is painted once into a temporary bitmap, the
/// region is shrunk out of it with HALFTONE, and the bitmap is freed straight away.
/// </summary>
public sealed class DesktopCapture : IDesktopCapture
{
    public DesktopSample? Capture(PixelRect region, int scale)
    {
        scale = Math.Max(1, scale);
        var desktop = FindWindow("Progman", null);
        if (desktop == IntPtr.Zero || region.Width <= 0 || region.Height <= 0 || !GetWindowRect(desktop, out var rect))
        {
            return null;
        }

        var fullW = rect.Right - rect.Left;
        var fullH = rect.Bottom - rect.Top;
        var outW = Math.Max(1, region.Width / scale);
        var outH = Math.Max(1, region.Height / scale);
        if (fullW <= 0 || fullH <= 0)
        {
            return null;
        }

        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
        {
            return null;
        }

        IntPtr fullDc = IntPtr.Zero, fullBmp = IntPtr.Zero, fullOld = IntPtr.Zero;
        IntPtr smallDc = IntPtr.Zero, smallBmp = IntPtr.Zero, smallOld = IntPtr.Zero;
        try
        {
            fullDc = CreateCompatibleDC(screen);
            fullBmp = CreateCompatibleBitmap(screen, fullW, fullH);
            if (fullDc == IntPtr.Zero || fullBmp == IntPtr.Zero)
            {
                return null;
            }

            fullOld = SelectObject(fullDc, fullBmp);
            if (!PrintWindow(desktop, fullDc, PW_RENDERFULLCONTENT))
            {
                return null;
            }

            smallDc = CreateCompatibleDC(screen);
            smallBmp = CreateCompatibleBitmap(screen, outW, outH);
            smallOld = SelectObject(smallDc, smallBmp);
            SetStretchBltMode(smallDc, HALFTONE);
            SetBrushOrgEx(smallDc, 0, 0, IntPtr.Zero);
            if (!StretchBlt(smallDc, 0, 0, outW, outH, fullDc, region.X - rect.Left, region.Y - rect.Top, region.Width, region.Height, SRCCOPY))
            {
                return null;
            }

            var pixels = new byte[outW * outH * 4];
            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = outW,
                biHeight = -outH,
                biPlanes = 1,
                biBitCount = 32,
            };
            SelectObject(smallDc, smallOld);
            smallOld = IntPtr.Zero;
            if (GetDIBits(smallDc, smallBmp, 0, (uint)outH, pixels, ref header, 0) == 0)
            {
                return null;
            }

            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255; // GDI leaves alpha undefined
            }

            return new DesktopSample(outW, outH, pixels);
        }
        finally
        {
            if (smallOld != IntPtr.Zero) SelectObject(smallDc, smallOld);
            if (smallBmp != IntPtr.Zero) DeleteObject(smallBmp);
            if (smallDc != IntPtr.Zero) DeleteDC(smallDc);
            if (fullOld != IntPtr.Zero) SelectObject(fullDc, fullOld);
            if (fullBmp != IntPtr.Zero) DeleteObject(fullBmp);
            if (fullDc != IntPtr.Zero) DeleteDC(fullDc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private const int SRCCOPY = 0x00CC0020;
    private const int HALFTONE = 4;
    private const uint PW_RENDERFULLCONTENT = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
}
