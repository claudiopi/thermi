using System.Globalization;
using Thermi.App.Preview;
using Thermi.Cli.Commands;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Translations;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Painting;

namespace Thermi.MacOS.Commands;

/// <summary>
/// <c>thermi preview</c> on macOS: <see cref="SnapshotPreview"/> painted with CoreGraphics and CoreText, in the Mac's look
/// and the main monitor's color space, so its pixels are the ones the overlay shows there; an empty snapshot file paints
/// "Sensors stopped", as the overlay shows it. The menu bar's items paint no preview of their own.
/// </summary>
internal static class Preview
{
    public static async Task<int> RunAsync(PreviewRequest request, TimeProvider time)
    {
        if (request.Icon is not null)
        {
            await Console.Error.WriteLineAsync("thermi: a Mac's menu bar items paint no preview.");
            return 2;
        }

        // AppKit's answers are read on its own thread, before anything is awaited, which would leave it.
        NSApplication.Init();
        var look = MacLook.Now();
        var screens = MacScreens.Read();
        var space = screens.Monitors.Count > 0 ? screens.Monitors[0].Space : Picture.Srgb;
        SynchronizationContext.SetSynchronizationContext(null);

        var config = await SnapshotPreview.SettingsAsync(request.SettingsPath, time, static () => false);
        if (await SnapshotPreview.ReadAsync(request.Snapshot, Console.Error) is not { } series)
        {
            return 2;
        }

        var overlay = config.Overlays[0];
        using var painter = new Painter(space);
        var shown = SnapshotPreview.Shown(config, series, baseClock: null, look.LightMenuBar, HostOs.MacOS);
        var drawn = OverlayLook.Of(overlay.Style, look.LightMenuBar, look.HighContrast);
        var scale = request.Scale * overlay.Size;
        using var picture = shown.SensorsStopped
            ? painter.PaintStopped(Texts.For(config.Language, CultureInfo.CurrentUICulture).Of(OverlayText.SensorsStopped), drawn, scale, shown.Items)
            : painter.Paint(shown.Items, drawn, scale);
        var bytes = picture.Png();
        return await SnapshotPreview.WriteAsync(request.Png, png => png.Write(bytes), Console.Error);
    }
}
