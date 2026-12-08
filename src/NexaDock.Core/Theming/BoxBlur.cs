using System;

namespace NexaDock.Core.Theming;

/// <summary>
/// Separable box blur on a top-down BGRA buffer. Three passes look close to a Gaussian; on a
/// quarter-size strip of wallpaper it takes a millisecond or two.
/// </summary>
public static class BoxBlur
{
    public static void Apply(byte[] bgra, int width, int height, int radius, int passes = 3)
    {
        if (width <= 0 || height <= 0 || radius <= 0 || bgra.Length < width * height * 4)
        {
            return;
        }

        var scratch = new byte[width * height * 4];
        for (var i = 0; i < passes; i++)
        {
            Horizontal(bgra, scratch, width, height, radius);
            Vertical(scratch, bgra, width, height, radius);
        }
    }

    private static void Horizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        var span = r * 2 + 1;
        for (var y = 0; y < h; y++)
        {
            var row = y * w * 4;
            for (var c = 0; c < 4; c++)
            {
                var sum = 0;
                for (var k = -r; k <= r; k++)
                {
                    sum += src[row + Math.Clamp(k, 0, w - 1) * 4 + c];
                }

                for (var x = 0; x < w; x++)
                {
                    dst[row + x * 4 + c] = (byte)(sum / span);
                    var add = Math.Min(x + r + 1, w - 1);
                    var remove = Math.Max(x - r, 0);
                    sum += src[row + add * 4 + c] - src[row + remove * 4 + c];
                }
            }
        }
    }

    private static void Vertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        var span = r * 2 + 1;
        var stride = w * 4;
        for (var x = 0; x < w; x++)
        {
            for (var c = 0; c < 4; c++)
            {
                var col = x * 4 + c;
                var sum = 0;
                for (var k = -r; k <= r; k++)
                {
                    sum += src[Math.Clamp(k, 0, h - 1) * stride + col];
                }

                for (var y = 0; y < h; y++)
                {
                    dst[y * stride + col] = (byte)(sum / span);
                    var add = Math.Min(y + r + 1, h - 1);
                    var remove = Math.Max(y - r, 0);
                    sum += src[add * stride + col] - src[remove * stride + col];
                }
            }
        }
    }
}
