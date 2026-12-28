using ARealmReorganized.Logic;
using Xunit;

namespace ARealmReorganized.Tests;

public class PictureShrinkTests
{
    private static byte[] Fill(int width, int height, Func<int, int, byte[]> pixel) =>
        Enumerable.Range(0, width * height).SelectMany(i => pixel(i % width, i / width)).ToArray();

    [Fact]
    public void OneColourStaysThatColour()
    {
        var small = PictureShrink.Shrink(Fill(80, 80, (_, _) => [10, 120, 240, 255]), 320, 80, 80, 23, 23);
        Assert.Equal(23 * 23 * 4, small.Length);
        Assert.All(small.Chunk(4), p => Assert.Equal(new byte[] { 10, 120, 240, 255 }, p));
    }

    [Fact]
    public void WhatIsBehindASeeThroughPixelDoesNotShow()
    {
        // Red on the left; on the right nothing, though the hidden colour there is green.
        var small = PictureShrink.Shrink(Fill(64, 64, (x, _) => x < 31 ? [0, 0, 255, 255] : [0, 255, 0, 0]), 256, 64, 64, 10, 10);
        Assert.All(small.Chunk(4), p => Assert.Equal(0, p[1]));
        Assert.Contains(small.Chunk(4), p => p[3] is > 0 and < 255);
    }

    [Fact]
    public void SidesDoNotSwapAndPaddingIsSkipped()
    {
        // 40 wide and 20 high, in rows of 200 bytes: the last 40 of each are padding.
        var pixels = Enumerable.Repeat((byte)77, 200 * 20).ToArray();
        for (var y = 0; y < 20; y++)
            for (var x = 0; x < 40; x++)
                new byte[] { (byte)(x < 20 ? 0 : 200), (byte)(y < 10 ? 0 : 200), 0, 255 }.CopyTo(pixels, y * 200 + x * 4);
        var small = PictureShrink.Shrink(pixels, 200, 40, 20, 8, 4);
        // A hard edge comes out a touch stronger than it was, so close is right.
        void Near(byte[] expected, int x, int y)
        {
            for (var c = 0; c < 4; c++) Assert.InRange(small[(y * 8 + x) * 4 + c], expected[c] - 8, expected[c] + 8);
        }
        Near([0, 0, 0, 255], 0, 0);
        Near([200, 0, 0, 255], 7, 0);
        Near([0, 200, 0, 255], 0, 3);
        Near([200, 200, 0, 255], 7, 3);
    }

    [Fact]
    public void EveryPixelCounts()
    {
        // Thin stripes, one pixel in eight: skipping pixels would show some stripes in full and lose others.
        var small = PictureShrink.Shrink(Fill(512, 8, (x, _) => x % 8 == 0 ? [255, 255, 255, 255] : [0, 0, 0, 255]), 2048, 512, 8, 64, 1);
        Assert.All(small.Chunk(4).Skip(4).Take(56), p => Assert.InRange(p[0], 28, 36));
    }
}
