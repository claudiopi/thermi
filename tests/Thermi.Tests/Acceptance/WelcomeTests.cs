using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Link;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Agents;
using Thermi.Tests.Bridge;
using ItemHistory = Thermi.Core.Look.ItemHistory;

namespace Thermi.Tests.Acceptance;

/// <summary>Spec 009's welcome: what thermi's first start opens, on every OS.</summary>
public sealed class WelcomeTests : IDisposable
{
    private readonly SettingsFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // A6. Only a first start, which found no settings file, opens the window, on the welcome, and only where the overlay is
    // installed. The welcome offers each choice drawn as the first overlay holding it shows on this PC, what it leaves out
    // left out, and is read with the names of what it draws, until the tips after it show, which the settings keep.
    [Theory] // Rows: each start
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task TheFirstStartOpensTheWelcome(bool firstStart, bool sensorsOnly, bool welcomes)
    {
        await using var settings = await _folder.LoadedAsync(ThermiConfig.New);
        var channel = new Channel();
        var end = new OverlayEnd(channel, settings, new ItemHistory(_folder.Clock), () => { });
        var desktop = TestRecordings.Read(TestRecordings.Admin);

        end.Start(firstStart, sensorsOnly);
        var choices = await ChoicesAsync(settings, desktop, channel.Opened.Exists(opened => opened.Welcome));

        Assert.Equal(welcomes ? [(0, null, false, true)] : [], channel.Opened);
        var shown = JsonSerializer.SerializeToNode(choices, BridgeCalls.Options)!.AsArray();
        shown.OfType<JsonObject>().ToList().ForEach(choice => choice.Remove("picture"));
        Assert.True(JsonNode.DeepEquals(welcomes ? Recorded() : new JsonArray(), shown), shown.ToJsonString());
        Assert.True(settings.Config.TipsSeen);
    }

    // The window as the overlay's first start opens it, or as any other start does, on a recording read once.
    private async Task<IReadOnlyList<PresetView>> ChoicesAsync(App.SettingsFile.Settings settings, Snapshot desktop, bool welcome)
    {
        var feed = new RecordedFeed([desktop]);
        using var stop = new CancellationTokenSource();
        var reading = feed.RunAsync(stop.Token);
        var start = new PageStart(1, Texts.English, _folder.Clock, feed, _folder.File, NullLogger.Instance) { Load = _ => { }, Welcome = welcome };
        var turn = new ConcurrentQueue<Action>();
        using var bridge = new PageBridge(
            new DesktopHost(HostDesktop.Windows), start, new WindowEditor(settings, turn.Enqueue, _folder.Log, _folder.Clock),
            new ChartHistory(_folder.Clock), turn.Enqueue);
        bridge.Arrived();
        while (turn.TryDequeue(out var action))
        {
            action();
        }

        var choices = await bridge.Welcome(0);
        await bridge.TipsSeen();
        Assert.Empty(await bridge.Welcome(0));
        await stop.CancelAsync();
        await reading;
        return choices;
    }

    // What C# shows of each choice on the admin recording, which has no game in front, so no FPS or frame time: the page's
    // fake answers the welcome with it.
    private static JsonNode Recorded() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(TestFiles.Root, "src", "Thermi.Settings.Web", "tests", "oracle", "welcome.json")))!;

    private sealed class Channel : IWindowChannel
    {
        public List<(int Overlay, string? Item, bool SizeRow, bool Welcome)> Opened { get; } = [];

        public bool WindowOpen() => false;

        public bool Send(WindowMessage message, bool front) => false;

        public void Open(int overlay, string? item, bool sizeRow, bool welcome) => Opened.Add((overlay, item, sizeRow, welcome));
    }
}
