using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Thermi.Core.Look;
using Thermi.Core.Tray;
using Thermi.Windows.Tray;

namespace Thermi.Windows.Tests;

/// <summary>thermi's mark as the program's icon, the README's logo and the installer's pictures, each drawn by the tray's painter.</summary>
public sealed class ProgramIconTests
{
    // Set to 1, the test draws the icon, the logos and the installer's pictures into their files first: scripts/mark-icon.ps1.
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

    // The program's icon is the mark in its app form, drawn by the tray's painter at each size Windows asks of an icon,
    // hand-placed pixels included, and so are the README's logo and the installer's pictures; `pwsh scripts/mark-icon.ps1`
    // draws them again after the mark changes. Another Windows may smooth the vector's edges a little differently, so a
    // channel may differ by a little.
    [Fact]
    public void TheProgramsIconIsTheMark()
    {
        var file = Path.Combine(TestRecordings.RepoRoot(), "src", "Thermi.Windows", "thermi.ico");
        var painted = ProgramIconSizes.Select(size => Mark(ProgramIconInk, size)).ToList();
        var logos = Logos.Select(logo => (Path: Path.Combine(TestRecordings.RepoRoot(), "docs", "images", logo.File), Picture: Mark(logo.Ink, 256)))
            .Concat(InstallerPictures.Select(picture =>
                (Path: Path.Combine(TestRecordings.RepoRoot(), "src", "Thermi.Installer", picture.File), Picture: Installer(picture.Size, picture.Mark))))
            .ToList();
        if (Environment.GetEnvironmentVariable(IconWriting) == "1")
        {
            File.WriteAllBytes(file, IconFile(painted));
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

        foreach (var (path, picture) in logos)
        {
            using var stored = new Bitmap(path);
            AssertSame(picture, stored);
        }

        painted.Concat(logos.Select(logo => logo.Picture)).ToList().ForEach(picture => picture.Dispose());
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
