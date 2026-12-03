using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using Thermi.Core.Look;
using Thermi.Core.Painting;
using Thermi.Core.Tray;
using Thermi.Windows.Painting;
using Thermi.Windows.Tray;

namespace Thermi.Windows.Tests;

/// <summary>
/// thermi's mark as the program's icon on Windows and on a Mac, thermi.ico and thermi.icns, the README's logo, the installers'
/// pictures and the .dmg's backgrounds, each drawn by the tray's painter.
/// </summary>
public sealed class ProgramIconTests
{
    // Set to 1, the test draws the icons, thermi.ico and thermi.icns, the logos, the installer's pictures and the .dmg's
    // backgrounds into their files first: scripts/mark-icon.ps1.
    private const string IconWriting = "THERMI_WRITE_ICON";

    // Every size Windows shows a program's icon at, from 100 % to 250 % and Explorer's largest view.
    private static readonly int[] ProgramIconSizes = [16, 20, 24, 32, 40, 48, 64, 256];

    // The line under the mark sits on light and dark alike, in Explorer, Start and the taskbar, so it is a middle gray.
    private static readonly Rgb ProgramIconInk = Rgb.Parse("#8A8A8A");

    // The README's logo, with its line in GitHub's text color for each theme.
    private static readonly (string File, Rgb Ink)[] Logos = [("thermi-light.png", Rgb.Parse("#1F2328")), ("thermi-dark.png", Rgb.Parse("#F0F6FC"))];

    // The MSIs' banner and their first and last pages' picture, at the sizes WiX's pages stretch them to, on the gray
    // Windows draws every page and checkbox on: the banner's mark on the right, where WiX's pages leave their titles room,
    // and the page's large on the left, beside the texts (src/Thermi.Installer/Pages.wxs).
    private static readonly (string File, Size Size, Rectangle Mark)[] InstallerPictures =
        [("thermi-banner.bmp", new(493, 58), new(437, 9, 40, 40)), ("thermi-page.bmp", new(493, 312), new(26, 92, 128, 128))];

    private static readonly Color DialogGray = Color.FromArgb(240, 240, 240);

    // The line under the mark on that gray, as dark as the README's on a light page.
    private static readonly Rgb InstallerInk = Rgb.Parse("#1F2328");

    // thermi.app's icon: each frame an .icns holds, by its type, as iconutil names a 16 to 512 pt icon at 2x and 128 to
    // 512 pt at 1x. The Finder of macOS 26 draws a PNG of 16 or 32 pt at 1x, icp4 and icp5, as noise, so macOS scales those
    // from the 2x frames.
    private static readonly (string Type, int Size)[] MacIconFrames =
    [
        ("ic11", 32), ("ic12", 64), ("ic07", 128), ("ic13", 256), ("ic08", 256), ("ic14", 512), ("ic09", 512), ("ic10", 1024),
    ];

    // The rounded square every Mac app's icon is since Big Sur, dark, for the mark's colors to stand out on, its line light.
    private static readonly (Rgb Top, Rgb Bottom, Rgb Ink) MacTile = (Rgb.Parse("#2E2E3A"), Rgb.Parse("#121217"), Rgb.Parse("#ECECF1"));

    // The .dmg's window in points, with thermi.app's icon and the link to Applications at their middles, as
    // scripts/macos-app.ps1 places them; its background is light, as Finder draws its icons' labels for.
    private static readonly (Size Window, Point App, Point Link) Dmg = (new(640, 400), new(170, 190), new(470, 190));

    private static readonly (Rgb Top, Rgb Bottom) DmgBackground = (Rgb.Parse("#FBFBFD"), Rgb.Parse("#ECECF2"));

    // At 1x and for Retina screens, which tiffutil puts together in the one picture Finder takes.
    private static readonly (string Name, int Scale)[] DmgPictures = [("background.png", 1), ("background@2x.png", 2)];

    // The program's icon is the mark in its app form, drawn by the tray's painter at each size Windows asks of an icon,
    // hand-placed pixels included, and so are thermi.icns at each size a Mac asks, the README's logo, the installer's
    // pictures and the .dmg's backgrounds; `pwsh scripts/mark-icon.ps1`
    // draws them again after the mark changes. Another Windows may smooth the vector's edges a little differently, so a
    // channel may differ by a little.
    [Fact]
    public void TheProgramsIconIsTheMark()
    {
        var file = Path.Combine(TestRecordings.RepoRoot(), "src", "Thermi.Windows", "thermi.ico");
        var macFile = Path.Combine(TestRecordings.RepoRoot(), "src", "Thermi.MacOS", "thermi.icns");
        var painted = ProgramIconSizes.Select(size => Mark(ProgramIconInk, size)).ToList();
        var mac = MacIconFrames.Select(frame => frame.Size).Distinct().ToDictionary(size => size, MacIcon);
        var logos = Logos.Select(logo => (Path: Path.Combine(TestRecordings.RepoRoot(), "docs", "images", logo.File), Picture: Mark(logo.Ink, 256)))
            .Concat(InstallerPictures.Select(picture =>
                (Path: Path.Combine(TestRecordings.RepoRoot(), "src", "Thermi.Installer", picture.File), Picture: Installer(picture.Size, picture.Mark))))
            .Concat(DmgPictures.Select(picture =>
                (Path: Path.Combine(TestRecordings.RepoRoot(), "src", "Thermi.MacOS", "Dmg", picture.Name), Picture: DmgWindow(picture.Scale))))
            .ToList();
        if (Environment.GetEnvironmentVariable(IconWriting) == "1")
        {
            File.WriteAllBytes(file, IconFile(painted));
            File.WriteAllBytes(macFile, MacIconFile(MacIconFrames.Select(frame => (frame.Type, mac[frame.Size]))));
            logos.ForEach(logo => logo.Picture.Save(logo.Path, logo.Path.EndsWith(".bmp", StringComparison.Ordinal) ? ImageFormat.Bmp : ImageFormat.Png));
        }

        var icon = File.ReadAllBytes(file);
        Assert.Equal(ProgramIconSizes.Length, BitConverter.ToUInt16(icon, 4));
        foreach (var (picture, at) in painted.Select((picture, at) => (picture, at)))
        {
            var entry = 6 + (16 * at);
            using var stream = new MemoryStream(icon, BitConverter.ToInt32(icon, entry + 12), BitConverter.ToInt32(icon, entry + 8));
            using var frame = new Bitmap(stream);
            AssertSame(picture, frame);
        }

        AssertSameFrames(mac, File.ReadAllBytes(macFile));
        foreach (var (path, picture) in logos)
        {
            using var stored = new Bitmap(path);
            AssertSame(picture, stored);
        }

        painted.Concat(logos.Select(logo => logo.Picture)).Concat(mac.Values).ToList().ForEach(picture => picture.Dispose());
    }

    private static Bitmap Mark(Rgb ink, int size) => TrayPainter.Paint(new TrayIcon(Guid.Empty, null, null, ink, "") { Mark = MarkState.App }, size);

    // Opaque, as a page's picture is: Windows Installer draws its bitmaps with no alpha.
    private static Bitmap Installer(Size size, Rectangle mark)
    {
        var picture = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(DialogGray);
        MarkPainter.Draw(g, MarkState.App, InstallerInk, mark);
        return picture;
    }

    // On Apple's grid for a 1024 px icon, an 824 px square with corners of 185.4 px leaves room for its shadow. The mark takes
    // the square's middle 80 %, on whole pixels, so the hand-placed one stays sharp at 32 px.
    private static Bitmap MacIcon(int size)
    {
        var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var unit = size / 1024f;
        var inset = 100 * unit;
        var tile = new RectangleF(inset, inset, size - (2 * inset), size - (2 * inset));
        var radius = tile.Width * 185.4f / 824;
        if (size >= 64)
        {
            Shadow(g, tile, radius, unit);
        }

        using var shape = PainterShapes.Rounded(tile, radius);
        using var fill = new LinearGradientBrush(tile, PainterShapes.Drawn(MacTile.Top), PainterShapes.Drawn(MacTile.Bottom), LinearGradientMode.Vertical);
        g.FillPath(fill, shape);
        var side = (int)Math.Round(tile.Width * 0.8);
        var at = (size - side) / 2;
        MarkPainter.Draw(g, MarkState.App, MacTile.Ink, new RectangleF(at, at, side, side));
        return picture;
    }

    // A soft shadow under the square, a little below it, in faint layers that grow, as Apple's template casts it.
    private static void Shadow(Graphics g, RectangleF tile, float radius, float unit)
    {
        using var shade = new SolidBrush(Color.FromArgb(9, 0, 0, 0));
        for (var layer = 1; layer <= 8; layer++)
        {
            var spread = layer * 3 * unit;
            var box = new RectangleF(tile.X - spread, tile.Y - spread + (12 * unit), tile.Width + (2 * spread), tile.Height + (2 * spread));
            using var path = PainterShapes.Rounded(box, radius + spread);
            g.FillPath(shade, path);
        }
    }

    // Behind the .dmg's two icons, an arrow from thermi.app to Applications in the mark's own gradient: where to drag it, with
    // no word to translate.
    private static Bitmap DmgWindow(int scale)
    {
        var picture = new Bitmap(Dmg.Window.Width * scale, Dmg.Window.Height * scale, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(scale, scale);
        var window = new Rectangle(Point.Empty, Dmg.Window);
        var (top, bottom) = (PainterShapes.Drawn(DmgBackground.Top), PainterShapes.Drawn(DmgBackground.Bottom));
        using var fill = new LinearGradientBrush(window, top, bottom, LinearGradientMode.Vertical);
        g.FillRectangle(fill, window);
        var (from, to, y) = (Dmg.App.X + 96f, Dmg.Link.X - 96f, (float)Dmg.App.Y);
        var stops = MarkLook.Of(MarkState.App).Stops!;
        var span = new RectangleF(from - 4, y - 20, to - from + 8, 40);
        using var ink = new LinearGradientBrush(span, PainterShapes.Drawn(stops[0].Color), PainterShapes.Drawn(stops[^1].Color), LinearGradientMode.Horizontal)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [.. stops.Select(stop => PainterShapes.Drawn(stop.Color))],
                Positions = [.. stops.Select(stop => stop.At)],
            },
        };
        using var pen = new Pen(ink, 6) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, from, y, to - 1, y);
        g.DrawLines(pen, new PointF(to - 16, y - 16), new PointF(to, y), new PointF(to - 16, y + 16));
        return picture;
    }

    // Each frame of the stored .icns, in MacIconFrames' order, is the mark at its size.
    private static void AssertSameFrames(Dictionary<int, Bitmap> painted, byte[] icns)
    {
        var types = new List<string>();
        for (var offset = 8; offset < icns.Length;)
        {
            var type = Encoding.ASCII.GetString(icns, offset, 4);
            var length = BinaryPrimitives.ReadInt32BigEndian(icns.AsSpan(offset + 4));
            using var stream = new MemoryStream(icns, offset + 8, length - 8);
            using var frame = new Bitmap(stream);
            AssertSame(painted[MacIconFrames.First(each => string.Equals(each.Type, type, StringComparison.Ordinal)).Size], frame);
            types.Add(type);
            offset += length;
        }

        Assert.Equal(MacIconFrames.Select(frame => frame.Type), types);
    }

    // An .icns of PNG frames, which macOS reads at every size since 10.7: "icns" and the file's length, then each frame's
    // type, its length with its own 8 bytes, and its PNG, every number big-endian.
    private static byte[] MacIconFile(IEnumerable<(string Type, Bitmap Picture)> frames)
    {
        var entries = frames.Select(frame =>
        {
            using var png = new MemoryStream();
            frame.Picture.Save(png, ImageFormat.Png);
            return (frame.Type, Png: png.ToArray());
        }).ToList();
        var file = new byte[8 + entries.Sum(entry => 8 + entry.Png.Length)];
        Encoding.ASCII.GetBytes("icns").CopyTo(file, 0);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(4), file.Length);
        var offset = 8;
        foreach (var (type, png) in entries)
        {
            Encoding.ASCII.GetBytes(type).CopyTo(file, offset);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(offset + 4), 8 + png.Length);
            png.CopyTo(file, offset + 8);
            offset += 8 + png.Length;
        }

        return file;
    }

    private static void AssertSame(Bitmap painted, Bitmap stored)
    {
        Assert.Equal(painted.Size, stored.Size);
        var far = Enumerable.Range(0, stored.Height)
            .Sum(y => Enumerable.Range(0, stored.Width).Count(x => Differs(painted.GetPixel(x, y), stored.GetPixel(x, y))));
        Assert.True(far == 0, $"{far} pixels of the {painted.Width} px mark are not the mark's");
    }

    // A faint edge's color says little, so colors are compared where both pixels are at least half opaque.
    private static bool Differs(Color painted, Color stored)
    {
        const int Near = 24;
        var color = new[] { painted.R - stored.R, painted.G - stored.G, painted.B - stored.B }.Max(Math.Abs);
        return Math.Abs(painted.A - stored.A) > Near || (Math.Min(painted.A, stored.A) >= 128 && color > Near);
    }

    // An .ico of PNG frames, which Windows reads at every size since Vista: the header, one entry per frame, then the frames.
    private static byte[] IconFile(List<Bitmap> pictures)
    {
        var frames = pictures.Select(picture =>
        {
            using var png = new MemoryStream();
            picture.Save(png, ImageFormat.Png);
            return png.ToArray();
        }).ToList();
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Count);
        var offset = 6 + (16 * frames.Count);
        foreach (var (picture, frame) in pictures.Zip(frames))
        {
            // A side of 256 is written as 0, the byte's only way to say it.
            writer.Write((byte)(picture.Width % 256));
            writer.Write((byte)(picture.Height % 256));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frame.Length);
            writer.Write(offset);
            offset += frame.Length;
        }

        frames.ForEach(writer.Write);
        writer.Flush();
        return file.ToArray();
    }
}
