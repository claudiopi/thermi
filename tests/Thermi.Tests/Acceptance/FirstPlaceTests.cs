using System.Drawing;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Overlay;
using Thermi.App.Painting;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Placement.FirstRun;
using Thermi.Core.Settings;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The first overlay's first place on thermi's first start (docs/specs/009-first-run/spec.md, R16 and R17), written into
/// a settings file of the test's own, from taskbars recorded with UI Automation on a Windows 11 virtual machine.
/// </summary>
public sealed class FirstPlaceTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // A taskbar's things recorded, its monitor as Windows told it.
    private sealed record Layout(int[] Bounds, int[] Work, double Scale, int[] Taskbar, int[] Tray, int[][] Things)
    {
        public Screen Screen => new("primary", true, Rect(Bounds), Rect(Work), Scale) { Taskbar = Rect(Taskbar), Tray = Rect(Tray) };

        public IEnumerable<PixelRect> Taken => Things.Append(Tray).Select(Rect);

        public static PixelRect Rect(int[] box) => new(box[0], box[1], box[2], box[3]);
    }

    // The overlay is measured with FPS in, which shows once a game starts: few apps leave room beside the notification area
    // for all but FPS, so it goes in the room before the centered buttons; so many that they leave none near the
    // notification area, and the room by the widgets is short too, so the corner; aligned left, the widgets alone take
    // the room beside the notification area, and the overlay goes before them; at 150 %, the same few apps leave too
    // little room for it, so the corner, its margins scaled. In the corner it stands upright, and is measured so.
    [Theory]
    [InlineData("windows-11-centered-few-apps.json", 672 - 8)]
    [InlineData("windows-11-centered-many-apps.json", null)]
    [InlineData("windows-11-left-few-apps.json", 1650 - 8)]
    [InlineData("windows-11-centered-150.json", null)]
    public async Task TheFirstPlaceCoversNothingOnTheTaskbar(string recorded, int? right)
    {
        var cancel = TestContext.Current.CancellationToken;
        var layout = JsonSerializer.Deserialize<Layout>(await File.ReadAllTextAsync(TestRecordings.Path(Path.Combine("Taskbars", recorded)), cancel), Web)!;
        var things = new TaskbarThings([.. layout.Things.Select(Layout.Rect)]);
        var time = new FakeTimeProvider();
        var folder = Directory.CreateTempSubdirectory("thermi-first-place-");
        try
        {
            var file = Path.Combine(folder.FullName, "config.json");
            var place = await WrittenAsync(file, Measures(layout, () => Task.FromResult<TaskbarThings?>(things)), layout, time);
            var written = await File.ReadAllTextAsync(file, cancel);
            // A start that finds the settings writes no first place, so the person's own is never moved.
            Assert.Equal(place, await WrittenAsync(file, Measures(layout, () => NeverAsync(time)), layout, time));
            Assert.Equal(written, await File.ReadAllTextAsync(file, cancel));

            var margin = (int)Math.Round(Snaps.Margin * layout.Scale);
            var corner = (Right: layout.Work[2] - margin, Top: layout.Work[1] + (int)Math.Round(Snaps.BelowTop * layout.Scale));
            var box = new PixelRect(place.X, place.Y, place.X + place.Width, place.Y + place.Height);
            Assert.Equal(right ?? corner.Right, box.Right);
            if (right is null)
            {
                Assert.Equal(corner.Top, box.Top);
                Assert.True(box.Height > box.Width, $"{box} lies across in the corner");
            }
            else
            {
                Assert.True(box.Overlaps(Layout.Rect(layout.Taskbar)));
                Assert.All(layout.Taken, span => Assert.True(box.Right + margin <= span.Left || span.Right + margin <= box.Left, $"{box} covers {span}"));
            }

            // A host that cannot tell where its taskbar's things end, as one that never answers or a Linux desktop whose
            // panel thermi cannot read, puts it in the corner.
            foreach (var (name, unread) in new[] { ("never.json", Measures(layout, () => NeverAsync(time))), ("unread.json", FirstMeasures.Unread) })
            {
                var cornered = await WrittenAsync(Path.Combine(folder.FullName, name), unread, layout, time);
                Assert.Equal(corner, (cornered.X + cornered.Width, cornered.Y));
                Assert.True(cornered.Height > cornered.Width, $"{name} lies across in the corner");
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static FirstMeasures Measures(Layout layout, Func<Task<TaskbarThings?>> things) => new(things, () => [layout.Screen], () => new Wide());

    // Where the first overlay shows at its widest once the first start wrote its settings, read back from the file.
    private static async Task<OverlayPlace> WrittenAsync(string file, FirstMeasures measures, Layout layout, FakeTimeProvider time)
    {
        using var store = new ConfigStore(file, time, () => false);
        var writing = FirstPlacing.WriteAsync(store, measures, time, NullLogger.Instance);

        // The store waits out a missing file, and the host's measure its bound, on the test's clock.
        while (!writing.IsCompleted)
        {
            time.Advance(ConfigStore.Poll);
            await Task.Yield();
        }

        await writing;
        var config = ThermiConfigJson.Read(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Config;
        return OverlayPlaces.Of(config, FirstPlacing.InputOf(config), [layout.Screen], () => new Wide())[0]!;
    }

    // A host whose taskbar never answers, as UI Automation hung on it.
    private static async Task<TaskbarThings?> NeverAsync(TimeProvider time)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, time);
        return null;
    }

    // An overlay 70 px wide an item and 30 high at 100 %, its items one under another when it stands upright.
    private sealed class Wide : IOverlayPainter
    {
        public ((float Scale, (int Width, int Height)? Most, OverlayLook Look, string Items) Measured, float Scale)? Fitted { get; set; }

        public Size Measure(IReadOnlyList<OverlayItem> items, OverlayLook look, float scale) =>
            look.Orientation == Orientation.Vertical
                ? new((int)(70 * scale), (int)(30 * items.Count * scale))
                : new((int)(70 * items.Count * scale), (int)(30 * scale));

        public PaintedPicture Picture(IReadOnlyList<OverlayItem> items, OverlayLook look, float scale) => throw new NotSupportedException();

        public PaintedPicture Stopped(string text, OverlayLook look, float scale, IReadOnlyList<OverlayItem> beside) => throw new NotSupportedException();

        public void Dispose()
        {
            // It holds nothing.
        }
    }
}
