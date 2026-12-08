using NexaDock.Core.Theming;
using Xunit;

namespace NexaDock.Tests;

public class BoxBlurTests
{
    [Fact]
    public void Flat_colour_stays_the_same()
    {
        var px = new byte[10 * 4 * 4];
        for (var i = 0; i < px.Length; i += 4) { px[i] = 40; px[i + 1] = 80; px[i + 2] = 120; px[i + 3] = 255; }
        BoxBlur.Apply(px, 10, 4, 3);
        for (var i = 0; i < px.Length; i += 4)
        {
            Assert.Equal(40, px[i]);
            Assert.Equal(80, px[i + 1]);
            Assert.Equal(120, px[i + 2]);
        }
    }

    [Fact]
    public void Hard_edge_becomes_a_ramp()
    {
        const int w = 20, h = 2;
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = w / 2; x < w; x++)
                px[(y * w + x) * 4] = 255;
        BoxBlur.Apply(px, w, h, 2);
        Assert.Equal(0, px[0]);
        Assert.Equal(255, px[(w - 1) * 4]);
        var mid = px[(w / 2) * 4];
        Assert.InRange(mid, 60, 200);
        Assert.True(px[(w / 2 - 1) * 4] < mid);
    }
}
