using System;
using System.Collections.Generic;

namespace ARealmReorganized.Logic;

/// <summary>
/// Shrinks a picture so that every pixel of it counts. The graphics card reads only a few of them, which leaves the
/// edges of a small icon or logo rough.
/// </summary>
public static class PictureShrink
{
    // How far a pixel looks to each side, in pixels of the new picture.
    private const float Reach = 3f;

    /// <param name="pixels">Four bytes a pixel, the last one the opacity.</param>
    /// <param name="rowBytes">How many bytes a row takes, which can be more than its pixels need.</param>
    public static byte[] Shrink(ReadOnlySpan<byte> pixels, int rowBytes, int width, int height, int newWidth, int newHeight)
    {
        // Colours count by their opacity, so what's behind a see-through pixel doesn't bleed into the edge.
        var source = new float[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var from = y * rowBytes + x * 4;
                var to = (y * width + x) * 4;
                var opacity = pixels[from + 3] / 255f;
                for (var c = 0; c < 3; c++) source[to + c] = pixels[from + c] * opacity;
                source[to + 3] = pixels[from + 3];
            }
        }

        // Across first, then down.
        var across = Pass(source, width, height, newWidth, 4, width * 4);
        var both = Pass(across, height, newWidth, newHeight, newWidth * 4, 4);

        var result = new byte[newWidth * newHeight * 4];
        for (var i = 0; i < result.Length; i += 4)
        {
            var opacity = Math.Clamp(both[i + 3], 0f, 255f);
            if (opacity < 0.5f) continue;
            for (var c = 0; c < 3; c++) result[i + c] = ToByte(both[i + c] * 255f / opacity);
            result[i + 3] = ToByte(opacity);
        }
        return result;
    }

    // Shrinks one direction. step is how far apart two pixels in that direction are, line how far apart two lines are.
    private static float[] Pass(float[] source, int length, int lines, int newLength, int step, int line)
    {
        var acrossRows = step == 4;
        var result = new float[newLength * lines * 4];
        for (var i = 0; i < newLength; i++)
        {
            var weights = Weights(i, length, newLength);
            for (var l = 0; l < lines; l++)
            {
                var to = (acrossRows ? l * newLength + i : i * lines + l) * 4;
                foreach (var (index, weight) in weights)
                {
                    var from = l * line + index * step;
                    for (var c = 0; c < 4; c++) result[to + c] += source[from + c] * weight;
                }
            }
        }
        return result;
    }

    // Which old pixels make up a new one, and how much each counts. Together they count for one.
    private static List<(int Index, float Weight)> Weights(int position, int length, int newLength)
    {
        var ratio = Math.Max(1f, length / (float)newLength);
        var middle = (position + 0.5f) * length / newLength - 0.5f;
        var weights = new List<(int Index, float Weight)>();
        var sum = 0f;
        for (var i = (int)MathF.Ceiling(middle - Reach * ratio); i <= middle + Reach * ratio; i++)
        {
            var weight = Lanczos((i - middle) / ratio);
            weights.Add((Math.Clamp(i, 0, length - 1), weight));
            sum += weight;
        }
        for (var i = 0; i < weights.Count; i++) weights[i] = (weights[i].Index, weights[i].Weight / sum);
        return weights;
    }

    private static float Lanczos(float x)
    {
        if (MathF.Abs(x) < 0.0001f) return 1f;
        if (MathF.Abs(x) >= Reach) return 0f;
        var angle = MathF.PI * x;
        return Reach * MathF.Sin(angle) * MathF.Sin(angle / Reach) / (angle * angle);
    }

    private static byte ToByte(float value) => (byte)Math.Clamp(MathF.Round(value), 0f, 255f);
}
