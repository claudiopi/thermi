using System.Buffers.Binary;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// A picture's pixels, from what <c>thermi preview</c> or the screen's capture wrote: macOS's own <c>sips</c> turns it into
/// an uncompressed BMP, which needs no library to read.
/// </summary>
internal sealed class Picture
{
    private readonly uint[] _pixels;

    private Picture(int width, int height, uint[] pixels)
    {
        Width = width;
        Height = height;
        _pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The PNG at <paramref name="path"/>, as <c>sips</c> turned it into a BMP beside it.</summary>
    public static async Task<Picture> ReadAsync(OwnSession session, string path, CancellationToken cancel)
    {
        var bitmap = Path.ChangeExtension(path, ".bmp");
        var turned = await session.RunAsync("sips", ["-s", "format", "bmp", path, "--out", bitmap], cancel: cancel).ConfigureAwait(false);
        return turned.Exit == 0
            ? FromBitmap(await File.ReadAllBytesAsync(bitmap, cancel).ConfigureAwait(false))
            : throw new InvalidOperationException($"sips did not read {path}: {turned.Error}");
    }

    /// <summary>
    /// How many pixels differ from <paramref name="other"/>'s by more than <paramref name="levels"/> in a channel, over the
    /// whole of a picture of the same size, or of all but the square of <paramref name="corners"/> pixels at each corner,
    /// where a window's rounding shows what is behind it.
    /// </summary>
    public int Differing(Picture other, int levels = 0, int corners = 0)
    {
        var compared = Comparable(other);
        return _pixels.Where((pixel, at) => !InCorner(at, corners) && Apart(pixel, compared._pixels[at]) > levels).Count();
    }

    private bool InCorner(int at, int corners)
    {
        var (x, y) = (at % Width, at / Width);
        return (x < corners || x >= Width - corners) && (y < corners || y >= Height - corners);
    }

    // How far apart two pixels' farthest channels lie, from 0 for the same pixel to 255.
    private static int Apart(uint one, uint other) =>
        Enumerable.Range(0, 4).Max(channel => Math.Abs((int)((one >> (channel * 8)) & 0xFF) - (int)((other >> (channel * 8)) & 0xFF)));

    /// <summary>
    /// How many pixels differ from <paramref name="preview"/>'s where it draws opaque: <c>thermi preview</c> paints nothing
    /// where the overlay draws nothing, which the screen shows as what is behind it, and blends its edges with it.
    /// </summary>
    public int DifferingWhereDrawn(Picture preview)
    {
        var compared = Comparable(preview);
        var drawn = Enumerable.Range(0, _pixels.Length).Where(at => compared._pixels[at] >> 24 == 0xFF).ToList();
        return drawn.Count > 0
            ? drawn.Count(at => _pixels[at] != preview._pixels[at])
            : throw new InvalidOperationException("The preview draws nothing opaque to compare the screen with.");
    }

    /// <summary>How bright the picture is at its middle, from 0 for black to 255 for white, as the eye weighs its colors.</summary>
    public int Brightness()
    {
        var pixel = _pixels[(Height / 2 * Width) + (Width / 2)];
        return (int)((0.299 * ((pixel >> 16) & 0xFF)) + (0.587 * ((pixel >> 8) & 0xFF)) + (0.114 * (pixel & 0xFF)));
    }

    /// <summary>
    /// How many pixels are of a color, not a gray: those whose channels lie more than a fifth of their range apart, as a
    /// template image macOS tints in one color, black or white, never has.
    /// </summary>
    public int Colorful() => _pixels.Count(pixel =>
    {
        int[] channels = [(int)((pixel >> 16) & 0xFF), (int)((pixel >> 8) & 0xFF), (int)(pixel & 0xFF)];
        return channels.Max() - channels.Min() > 51;
    });

    /// <summary>
    /// A pixel where the picture draws nothing, nearest its middle, and at least <see cref="Clear"/> pixels from any it
    /// draws: where a click passes through, as the overlay takes the pointer over its pills' outline by whole pixels; and
    /// outside the square of <paramref name="corner"/> pixels at its bottom right, a floating overlay's resize corner.
    /// </summary>
    public (int X, int Y) Nothing(int corner)
    {
        var away = Away();
        var clear = Enumerable.Range(0, _pixels.Length)
            .Where(at => away[at] >= Clear)
            .Select(at => (X: at % Width, Y: at / Width))
            .Where(pixel => pixel.X < Width - corner || pixel.Y < Height - corner)
            .ToList();
        return clear.Count > 0
            ? clear.MinBy(pixel => Math.Abs(pixel.X - (Width / 2)) + Math.Abs(pixel.Y - (Height / 2)))
            : throw new InvalidOperationException("The picture draws everywhere.");
    }

    // How far a click where the picture draws nothing keeps from what it draws, in pixels.
    private const int Clear = 3;

    // Each pixel's distance from the nearest one the picture draws, in steps to any of its eight neighbors, as a walk
    // outward from every drawn pixel at once reaches it.
    private int[] Away()
    {
        var away = new int[_pixels.Length];
        var walk = new Queue<int>();
        for (var at = 0; at < _pixels.Length; at++)
        {
            away[at] = _pixels[at] >> 24 == 0 ? int.MaxValue : 0;
            if (away[at] == 0)
            {
                walk.Enqueue(at);
            }
        }

        while (walk.TryDequeue(out var at))
        {
            var (x, y) = (at % Width, at / Width);
            var near = from dy in new[] { -1, 0, 1 } from dx in new[] { -1, 0, 1 } select (X: x + dx, Y: y + dy);
            foreach (var next in near.Where(each => each.X >= 0 && each.Y >= 0 && each.X < Width && each.Y < Height).Select(each => (each.Y * Width) + each.X))
            {
                if (away[next] > away[at] + 1)
                {
                    away[next] = away[at] + 1;
                    walk.Enqueue(next);
                }
            }
        }

        return away;
    }

    private Picture Comparable(Picture other) => Width == other.Width && Height == other.Height
        ? other
        : throw new InvalidOperationException($"A picture of {Width}x{Height} compared with one of {other.Width}x{other.Height}.");

    // A BMP's pixels start where its header says, in rows from the bottom up unless its height is negative, each of 3 or 4
    // bytes a pixel, blue first, and padded to 4 bytes.
    private static Picture FromBitmap(byte[] bmp)
    {
        var start = BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(10));
        var width = BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(18));
        var height = BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(22));
        var bytes = BinaryPrimitives.ReadUInt16LittleEndian(bmp.AsSpan(28)) / 8;
        var stride = ((width * bytes) + 3) & ~3;
        var rows = Math.Abs(height);
        var pixels = new uint[width * rows];
        for (var row = 0; row < rows; row++)
        {
            var from = start + ((height > 0 ? rows - 1 - row : row) * stride);
            for (var column = 0; column < width; column++)
            {
                var at = from + (column * bytes);
                var alpha = bytes == 4 ? bmp[at + 3] : (byte)255;
                pixels[(row * width) + column] = (uint)((alpha << 24) | (bmp[at + 2] << 16) | (bmp[at + 1] << 8) | bmp[at]);
            }
        }

        return new Picture(width, rows, pixels);
    }
}
