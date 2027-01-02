using System;
using System.Collections.Generic;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Packaging;

/// <summary>
/// Bake only static, disjoint corners. Copying a pixel from exactly one source preserves
/// its RGBA even when the whole sprite is later tinted, faded or lit by the client.
/// </summary>
internal static class CMUWallSheet
{
    // SE, NE, NW, SW in IconSmooth's CornerFill notation. Rotations share the same
    // four-direction state. Bound atlas growth to ten states (160 KiB) per family.
    public static readonly string[] Patterns =
    [
        "0000", "1400", "1414", "1740", "1774", "3774", "1776", "0376", "5777", "7777"
    ];

    // Stock RSI frame order S, N, E, W. Rows are the four DirectionOffsets
    // used by IconSmooth, in the same order as the pattern digits.
    private static ReadOnlySpan<byte> Directions =>
    [
        0, 1, 2, 3,
        2, 3, 1, 0,
        1, 0, 3, 2,
        3, 2, 0, 1,
    ];

    public static bool Compose(IReadOnlyList<Image<Rgba32>> sources, string pattern, Image<Rgba32> result)
    {
        for (var dir = 0; dir < 4; dir++)
        {
            for (var y = 0; y < 32; y++)
            for (var x = 0; x < 32; x++)
            {
                Rgba32 pixel = default;
                for (var corner = 0; corner < 4; corner++)
                {
                    var frame = Directions[corner * 4 + dir];
                    var image = sources[pattern[corner] - '0'];
                    var source = image[x + (frame % 2) * 32, y + (frame / 2) * 32];
                    if (source.A == 0)
                        continue;
                    if (pixel.A != 0)
                        return false;

                    pixel = source;
                }

                result[x + (dir % 2) * 32, y + (dir / 2) * 32] = pixel;
            }
        }

        return true;
    }
}
