using System.Runtime.Versioning;
using Thermi.App.Preview;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Painting;

[assembly: SupportedOSPlatform("macos")]

namespace Thermi.MacOS.AppKit.Tests;

public sealed class OverlaySecondsTests
{
    private const int Seconds = 600;

    // A handle every 10 seconds at most, from the runtime's own: one a second left behind is what grew thermi.
    private const int Slack = Seconds / 10;

    // The overlay allocates so little that a collection of the youngest objects comes about every 18 seconds, and a full
    // one hardly ever, so a handle only a full collection frees piles up for as long as thermi runs.
    private const int Young = 18;

    // What the overlay does each second but show its panels and menu bar items, which no test may show: none of it may
    // leave a handle for a full collection to free.
    [Fact]
    public void TheOverlaysSecondsLeaveNoHandleBehind()
    {
        NSApplication.Init();
        var series = Recording();
        var config = new ThermiConfig();
        using var handles = new GcHandles();
        using var painter = new Painter(Picture.Srgb, reuse: true);
        using var measure = new FitPainter(Picture.Srgb);
        Assert.True(MacScreens.Read().Monitors.Count > 0, "AppKit tells no monitor: the reads of the screens would go untested.");
        Second(0);
        var before = handles.After(1);
        for (var second = 1; second <= Seconds; second++)
        {
            Second(second);
            if (second % Young == 0)
            {
                handles.After(0);
            }
        }

        var after = handles.After(1);

        Assert.True(after - before < Slack, $"{Seconds} seconds left {after - before} more GC handles: {before} before, {after} after.");

        void Second(int second)
        {
            var look = MacLook.Now();
            var screens = MacScreens.Read();
            _ = FullScreen.Monitors(screens);
            var scale = screens.Monitors.Count > 0 ? screens.Monitors[0].Backing : 2;
            var shown = SnapshotPreview.Shown(config, series[..((second % series.Length) + 1)], null, look.LightMenuBar, HostOs.MacOS);
            var drawn = OverlayLook.Of(config.Overlays[0].Style, look.LightMenuBar, look.HighContrast);
            _ = measure.Measure(shown.Items, drawn, (float)scale);
            using var image = painter.Paint(shown.Items, drawn, scale).Image();
        }
    }

    // Eight seconds of the Mac mini M4's readings under load, whose values change each second.
    private static Snapshot[] Recording()
    {
        using var stream = typeof(OverlaySecondsTests).Assembly.GetManifestResourceStream("mac-mini-m4-load.json")!;
        using var reader = new StreamReader(stream);
        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => SnapshotJson.Read(line)!)];
    }
}
