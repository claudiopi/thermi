using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using Thermi.App.Preview;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Windows.Painting;
using Thermi.Windows.Tray;
using Thermi.Windows.Updates;
using Thermi.Windows.Win32;
using Windows.Win32.System.Console;

namespace Thermi.Windows.Commands;

/// <summary>
/// <c>thermi preview</c> on Windows: <see cref="SnapshotPreview"/> painted with GDI+, on the desktop's taskbar and contrast;
/// an empty snapshot file paints "Sensors stopped", as the overlay shows it. A tray icon is painted at the notification
/// area's size. And <c>thermi-cli preview</c>'s picture of any overlay, for the readings of now. A picture Windows would
/// not paint exits with 1, saying why on stderr.
/// </summary>
internal static class Preview
{
    public static async Task<int> RunAsync(PreviewRequest request, TimeProvider time)
    {
        var config = await SnapshotPreview.SettingsAsync(request.SettingsPath, time, ThermiPaths.RunsInstalled);
        if (await SnapshotPreview.ReadAsync(request.Snapshot, Said()) is not { } series)
        {
            return 2;
        }

        if (request.Icon is { } id)
        {
            if (SnapshotPreview.Icon(config, series, id, CpuWatch.ReadBaseClock(), Desktop.LightTaskbar(), HostOs.Windows, Said()) is not { } icon)
            {
                return 2;
            }

            using var painted = TrayPainter.Paint(icon, TrayIcons.SizeAt((uint)Math.Round(96 * request.Scale)));
            return await WriteAsync(request.Png, png => painted.Save(png, ImageFormat.Png));
        }

        Bitmap bitmap;
        try
        {
            bitmap = Painting(() => Painted(config, 0, series, request.Scale));
        }
        catch (InvalidOperationException ex)
        {
            await Said().WriteLineAsync($"The overlay could not be painted: {ex.Message}");
            return 1;
        }

        using (bitmap)
        {
            return await WriteAsync(request.Png, png => bitmap.Save(png, ImageFormat.Png));
        }
    }

    /// <summary>
    /// An agent's picture: <paramref name="overlay"/> painted for one snapshot, as a PNG file holds it, laid on
    /// <see cref="Taskbar.Behind"/>, as a person sees it there: a client shows it on a backdrop of its own, where a clear
    /// background would leave light text on white.
    /// </summary>
    public static OverlayPng Png(ThermiConfig config, int overlay, Snapshot snapshot, float scale) => Painting(() =>
    {
        using var painted = Painted(config, overlay, [snapshot], scale);
        using var laid = new Bitmap(painted.Width, painted.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(laid))
        {
            graphics.Clear(PainterShapes.Drawn(Taskbar.Behind(Desktop.LightTaskbar(), Desktop.HighContrast())));
            graphics.DrawImage(painted, new Rectangle(0, 0, painted.Width, painted.Height));
        }

        using var png = new MemoryStream();
        laid.Save(png, ImageFormat.Png);
        return new OverlayPng(png.ToArray(), laid.Width, laid.Height);
    });

    /// <summary>The size <see cref="Png"/> paints at, measured without painting.</summary>
    public static (int Width, int Height) Measure(ThermiConfig config, int overlay, Snapshot snapshot, float scale) => Painting(() =>
    {
        var one = config.Overlays[overlay];
        using var painter = new Painter();
        var size = painter.Measure(Shown(config, [snapshot], CpuWatch.ReadBaseClock(), overlay), Look(one), scale * (float)one.Size);
        return (size.Width, size.Height);
    });

    internal static IReadOnlyList<OverlayItem> Shown(ThermiConfig config, IReadOnlyList<Snapshot> series, double? baseClock, int overlay = 0) =>
        SnapshotPreview.Shown(config, series, baseClock, Desktop.LightTaskbar(), HostOs.Windows, overlay, DriverOffer.Driver).Items;

    /// <summary>Why goes to <paramref name="said"/>, the terminal's error output when none is given.</summary>
    internal static Task<int> WriteAsync(string path, Action<Stream> save, TextWriter? said = null) => SnapshotPreview.WriteAsync(path, save, said ?? Said());

    // GDI+ says a picture it has no memory for as an argument it does not take, or as memory it ran out of; a command says
    // why instead of ending with it.
    private static T Painting<T>(Func<T> paint)
    {
        try
        {
            return paint();
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    // An empty series is the sensors stopped, as the overlay says it.
    private static Bitmap Painted(ThermiConfig config, int overlay, IReadOnlyList<Snapshot> series, float scale)
    {
        var one = config.Overlays[overlay];
        using var painter = new Painter();
        var shown = SnapshotPreview.Shown(config, series, CpuWatch.ReadBaseClock(), Desktop.LightTaskbar(), HostOs.Windows, overlay, DriverOffer.Driver);
        var look = Look(one);
        var size = scale * (float)one.Size;
        return shown.SensorsStopped
            ? painter.PaintStopped(Texts.For(config.Language, CultureInfo.CurrentUICulture).Of(OverlayText.SensorsStopped), look, size, shown.Items)
            : painter.Paint(shown.Items, look, size);
    }

    // In the light or dark and the high contrast the desktop has now, as the overlay paints itself.
    private static OverlayLook Look(OverlayConfig overlay) => OverlayLook.Of(overlay.Style, Desktop.LightTaskbar(), Desktop.HighContrast());

    private static TextWriter Said()
    {
        CommandLineOutput.Borrow(STD_HANDLE.STD_ERROR_HANDLE);
        return Console.Error;
    }
}
