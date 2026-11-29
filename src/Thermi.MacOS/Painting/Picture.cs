using System.Runtime.InteropServices;
using ImageIO;

namespace Thermi.MacOS.Painting;

/// <summary>
/// A picture the painter drew: a CoreGraphics bitmap of premultiplied BGRA, as the window server takes a layer's image,
/// drawn from its top left, as Core's layout places things. Its colors are in the color space of the monitor it shows on,
/// so the window server shows its pixels as they are, and <c>thermi preview</c> writes the very pixels the screen shows.
/// Its owner disposes it.
/// </summary>
internal sealed class Picture : IDisposable
{
    private readonly CGBitmapContext _context;

    /// <summary>sRGB, which the look's colors are in, and a picture's where no monitor gives its own.</summary>
    public static CGColorSpace Srgb { get; } = CGColorSpace.CreateSrgb() ?? throw new InvalidOperationException("CoreGraphics has no sRGB.");

    public Picture(int width, int height, CGColorSpace space)
    {
        (Width, Height, Space) = (Math.Max(1, width), Math.Max(1, height), space);
        _context = new CGBitmapContext(
            IntPtr.Zero, Width, Height, 8, Width * 4, space, CGBitmapFlags.PremultipliedFirst | CGBitmapFlags.ByteOrder32Little);
        _context.TranslateCTM(0, Height);
        _context.ScaleCTM(1, -1);
        // CoreText draws its glyphs upright in a context whose y grows downward only with its text flipped back.
        _context.TextMatrix = CGAffineTransform.MakeScale(1, -1);
        // The look's colors are sRGB's, as on Windows, matched to the monitor's space as they are drawn.
        _context.SetFillColorSpace(Srgb);
        _context.SetStrokeColorSpace(Srgb);
        _context.SetAllowsFontSmoothing(false);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The context that draws on the picture, in its pixels from its top left.</summary>
    public CGContext Context => _context;

    /// <summary>The color space the picture's pixels are in, as it was given: the context's own answer is a new wrapper each time.</summary>
    public CGColorSpace Space { get; }

    /// <summary>The pixels, row by row, four bytes each with no gap, as the bitmap holds them now.</summary>
    public unsafe ReadOnlySpan<byte> Pixels => new((void*)_context.Data, Width * Height * 4);

    /// <summary>Every pixel transparent, as a new picture's.</summary>
    public void Clear() => _context.ClearRect(new CGRect(0, 0, Width, Height));

    /// <summary>The picture as an image, which a layer shows and a copy keeps as it is now.</summary>
    public CGImage Image() => _context.ToImage() ?? throw new InvalidOperationException("CoreGraphics made no image of the picture.");

    /// <summary>The picture as a PNG, encoded by ImageIO, as <c>thermi preview</c> and "Copy as image" write it.</summary>
    public byte[] Png()
    {
        using var image = Image();
        using var data = new NSMutableData();
        using (var png = CGImageDestination.Create(data, "public.png", 1) ?? throw new InvalidOperationException("ImageIO writes no PNG."))
        {
            png.AddImage(image, (NSDictionary?)null);
            if (!png.Close())
            {
                throw new InvalidOperationException("ImageIO did not finish the PNG.");
            }
        }

        var bytes = new byte[(int)data.Length];
        Marshal.Copy(data.Bytes, bytes, 0, bytes.Length);
        return bytes;
    }

    public void Dispose() => _context.Dispose();
}
