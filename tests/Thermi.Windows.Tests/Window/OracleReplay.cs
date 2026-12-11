using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Windows.Tests.Archives;
using Thermi.Windows.Ui;
using Thermi.Windows.Ui.Web;

namespace Thermi.Windows.Tests.Window;

/// <summary>
/// One case of the fake bridge's oracle run through the real bridge: from its start (the settings file, the saved looks,
/// the readings and the window's language) every call goes over the bridge's wire as the page sends it, and each answer
/// holds what the bridge answered, the settings it then shows, its saved looks and the looks the overlays wear where they
/// changed, and its undo steps, as the page reads them next. The calls come at a person's pace, by the test's clock: a call that changes again
/// what the last one changed comes within the second that makes them one step, any other two seconds after.
/// </summary>
internal sealed class OracleReplay : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Sensors = new(JsonSerializerDefaults.Web);

    // The bridge's own names and enums, for the desktop and the answer of its own the fake reads, which the bridge's
    // generated JSON has no metadata for.
    private static readonly JsonSerializerOptions Bridged = new(BridgeCalls.Options)
    {
        TypeInfoResolver = JsonTypeInfoResolver.Combine(BridgeCalls.Options.TypeInfoResolver, new DefaultJsonTypeInfoResolver()),
    };
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // A person's pace: two calls of different controls are further apart than the second in which repeats are one step.
    private static readonly TimeSpan Apart = TimeSpan.FromSeconds(2);
    private static readonly string[] Values = ["value", "typed", "dx", "dy"];

    // The US layout, where AltGr types nothing, so the answers are the same on any PC.
    private static readonly HashSet<int> UsKeyboard = [];

    private readonly SettingsFolder _folder = new();
    private readonly Settings _settings;
    private readonly WindowBridge _bridge;
    private readonly TestFeed _feed;

    private OracleReplay(JsonObject start)
    {
        var config = start["settings"].Deserialize<ThermiConfig>(BridgeCalls.Options) ?? new ThermiConfig();
        _folder.Write(start["problem"] is null ? ThermiConfigJson.Write(config) : "{ \"version\": 2, \"overlays\": [");
        var saved = new SavedStyles(ConfigStore.StylesFolder(_folder.File));
        foreach (var (name, look) in start["looks"]?.AsObject() ?? [])
        {
            saved.Save(look.Deserialize<StyleConfig>(BridgeCalls.Options) ?? new StyleConfig(), name);
        }

        _settings = _folder.Settings();
        Assert.True(_folder.Settled(_settings.SyncAsync).IsCompletedSuccessfully);
        var language = start["texts"]?.GetValue<string>() ?? "en";
        var service = start["service"]?.GetValue<string>() switch
        {
            "stopped" => ServiceState.Stopped,
            "stale" => ServiceState.Stale,
            _ => ServiceState.Running,
        };
        var feed = new TestFeed { Latest = service == ServiceState.Stopped ? null : SnapshotOf(start["sensors"]), State = service };
        _feed = feed;
        var turn = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var editor = new WindowEditor(_settings, turn.Enqueue, _folder.Log, _folder.Clock);
        var environment = _folder.Window(feed) with
        {
            AltGrKeys = () => UsKeyboard,
            // Never the real pipe: a start without fans is a service that reports none.
            Fans = new Oracle.OracleFans(start["fans"]?.GetValue<string>(), () => feed.Latest),
        };
        var texts = language == "pseudo" ? Texts.Pseudo() : Texts.Of(language);
        _bridge = new WindowBridge(
            new WindowStart(0, _settings, texts, environment, _folder.Clock) { Pseudo = language == "pseudo" },
            editor,
            new ChartHistory(_folder.Clock),
            turn.Enqueue);
        _bridge.Arrived();
    }

    /// <summary>
    /// The settings the window shows as it opens on <paramref name="start"/> and the looks they wear, and each call's
    /// answer after it.
    /// </summary>
    public static async Task<(JsonNode? Shown, JsonNode? Worn, List<JsonObject> Answers)> RunAsync(JsonObject start, JsonArray calls, bool history = false)
    {
        await using var replay = new OracleReplay(start);
        if (history)
        {
            var folder = replay._folder.Window(replay._feed).History;
            await RecordedArchive.CopyTo(folder, SettingsFolder.Started);
            RecordedArchive.WriteGames(folder, SettingsFolder.Started);
        }

        var (shown, looks, worn) = (await replay.ResultOf("settings"), await replay.ResultOf("looks"), await replay.ResultOf("worn"));
        var (opened, wornFirst) = (shown, worn);
        var answers = new List<JsonObject>();
        JsonObject? last = null;
        foreach (var call in calls.OfType<JsonObject>())
        {
            if (!Repeats(last, call))
            {
                replay._folder.Clock.Advance(Apart);
            }

            last = call;
            var reply = await replay.AnswerOf(call["method"]?.GetValue<string>() ?? "", call["args"]?.AsArray() ?? []);
            var answer = reply["error"] is { } error
                ? new JsonObject { ["error"] = error.DeepClone() }
                : new JsonObject { ["result"] = reply["result"]?.DeepClone() };
            var (now, nowLooks, nowWorn) = (await replay.ResultOf("settings"), await replay.ResultOf("looks"), await replay.ResultOf("worn"));
            if (!JsonNode.DeepEquals(now, shown))
            {
                answer["settings"] = now?.DeepClone();
            }

            if (!JsonNode.DeepEquals(nowLooks, looks))
            {
                answer["looks"] = nowLooks?.DeepClone();
            }

            if (!JsonNode.DeepEquals(nowWorn, worn))
            {
                answer["worn"] = nowWorn?.DeepClone();
            }

            answer["steps"] = await replay.ResultOf("steps");
            (shown, looks, worn) = (now, nowLooks, nowWorn);
            answers.Add(answer);
        }

        return (opened, wornFirst, answers);
    }

    public async ValueTask DisposeAsync()
    {
        _bridge.Dispose();
        await _settings.DisposeAsync();
        _folder.Dispose();
    }

    // A call that changes again what the last one changed, as a held key or a nudge does, comes within its second.
    private static bool Repeats(JsonObject? last, JsonObject call) =>
        last is not null && JsonNode.DeepEquals(last["method"], call["method"]) && JsonNode.DeepEquals(Control(last), Control(call));

    // What a call changes, without the value it sets there.
    private static JsonNode? Control(JsonObject call)
    {
        if (call["args"]?.AsArray().FirstOrDefault()?.DeepClone() is not JsonObject edit)
        {
            return call["args"]?.DeepClone();
        }

        foreach (var value in Values)
        {
            edit.Remove(value);
        }

        return edit;
    }

    /// <summary>The fake catalog's own call for what its search finds, which <see cref="CatalogSearch"/> answers.</summary>
    public const string CatalogSearchMethod = "catalogSearch";

    /// <summary>The fake window's own call for what Core decides of a desktop, which <see cref="Desktop"/> answers.</summary>
    public const string DesktopMethod = "desktop";

    /// <summary>Whether Core answers <paramref name="call"/> itself, with no bridge: the fake's own calls.</summary>
    public static bool AnsweredByCore(JsonObject call) => call["method"]?.GetValue<string>() is CatalogSearchMethod or DesktopMethod;

    /// <summary>
    /// Whether <paramref name="call"/> is the fake's on the history, which a replay of its own answers on a copy of the
    /// recorded history (<see cref="RecordedArchive"/>) and its games, as the call names it: a span's chart, by its item and
    /// what the page asks, the settings, the sensors and the language; an item's games, by the item, the settings and the
    /// language; the history's size, by the language; and its clearing. A chart, the games or a size after the page cleared
    /// the history says so.
    /// </summary>
    public static bool AnsweredApart(JsonObject call) =>
        call["method"]?.GetValue<string>() is SpanChartMethod or GamesMethod or HistorySizeMethod or ClearHistoryMethod;

    public static async Task<JsonNode?> ApartAnswer(JsonObject call)
    {
        var method = call["method"]?.GetValue<string>() ?? "";
        var args = call["args"]?.AsArray() ?? [];
        List<JsonNode?> named = method switch
        {
            SpanChartMethod => [.. args.Skip(2)],
            GamesMethod => [args.ElementAtOrDefault(1), null, .. args.Skip(2)],
            _ => [null, null, .. args],
        };
        var start = new JsonObject
        {
            ["settings"] = named.ElementAtOrDefault(0)?.DeepClone() ?? new JsonObject(),
            ["looks"] = new JsonObject(),
            ["sensors"] = named.ElementAtOrDefault(1)?.DeepClone() ?? "admin",
            ["service"] = "running",
            ["texts"] = named.ElementAtOrDefault(2)?.DeepClone() ?? "en",
            ["problem"] = null,
        };
        var calls = new JsonArray();
        if (named.ElementAtOrDefault(3)?.GetValue<bool>() == true)
        {
            calls.Add(new JsonObject { ["method"] = ClearHistoryMethod, ["args"] = new JsonArray() });
        }

        var own = args.Take(method switch { SpanChartMethod => 2, GamesMethod => 1, _ => 0 }).Select(arg => arg?.DeepClone());
        calls.Add(new JsonObject { ["method"] = method, ["args"] = new JsonArray([.. own]) });
        var (_, _, answers) = await RunAsync(start, calls, history: true);
        Assert.Null(answers[^1]["error"]);
        return answers[^1]["result"]?.DeepClone();
    }

    private const string SpanChartMethod = "spanChart";
    private const string GamesMethod = "games";
    private const string HistorySizeMethod = "historySize";
    private const string ClearHistoryMethod = "clearHistory";

    public static JsonNode? CoreAnswer(JsonObject call)
    {
        var args = call["args"]?.AsArray() ?? [];
        return call["method"]?.GetValue<string>() == DesktopMethod ? Desktop(args) : CatalogSearch(args);
    }

    /// <summary>
    /// What Core decides of a desktop as its host says it, its OS, accent, extension, contrast, bar and whether the window
    /// is maximized, in the window's language: the fields of the status it sets, with whether it offers the driver, and
    /// the texts it says in that desktop's own words. The fake window's status and texts are these.
    /// </summary>
    public static JsonNode? Desktop(JsonArray args)
    {
        var desktop = args[0].Deserialize<HostDesktop>(Bridged) ?? HostDesktop.Windows;
        var texts = TextsOf(args[1]);
        var status = desktop.Of(new WindowStatus(Overlay: false, Driver: true, [], [], null));
        var words = desktop.Words(texts).All
            .Where(each => texts.All.GetValueOrDefault(each.Key) != each.Value)
            .OrderBy(each => each.Key, StringComparer.Ordinal)
            .ToDictionary(StringComparer.Ordinal);
        return JsonSerializer.SerializeToNode(
            new { OffersDriver = status.Driver, status.Os, status.Accent, status.Extension, status.Contrast, status.Bar, status.Caption, Words = words },
            Bridged);
    }

    /// <summary>
    /// What the catalog's search finds for a search, the types chosen, the sensors (a recording's name or the sensors
    /// themselves), the window's language and the user's names, as Core decides it for the window: each device found with
    /// what matched of its name, and its sensors in order, each with what matched of its name, its second line and the
    /// metric it feeds. The fake catalog shows its own rows in this order, with these marks.
    /// </summary>
    public static JsonNode? CatalogSearch(JsonArray args)
    {
        var texts = TextsOf(args[3]);
        var devices = SensorCatalog.Build(SnapshotOf(args[2]), args[4].Deserialize<IReadOnlyDictionary<string, string>>(BridgeCalls.Options), texts);
        var kinds = args[1].Deserialize<IReadOnlyList<SensorKind>>(BridgeCalls.Options) ?? [];
        var found = SensorCatalog.Filter(devices, args[0]?.GetValue<string>() ?? "", kinds, texts);
        return JsonSerializer.SerializeToNode(
            found.Select(device => new
            {
                device.Id,
                device.Marks,
                Sensors = device.Sensors.Select(row => new
                {
                    row.Id,
                    Marks = row.Found?.Title,
                    LineMarks = row.Found?.Detail,
                    row.Found?.Alias,
                    row.Found?.AliasMarks,
                }),
            }),
            Sensors);
    }

    private static Texts TextsOf(JsonNode? language) => language?.GetValue<string>() switch
    {
        "pseudo" => Texts.Pseudo(),
        { } code => Texts.Of(code),
        null => Texts.English,
    };

    private static Snapshot SnapshotOf(JsonNode? sensors) => sensors is JsonValue name
        ? TestRecordings.Read($"ryzen-9950x-rtx-5060-ti-{name.GetValue<string>()}.json")
        : new Snapshot(sensors.Deserialize<List<RawSensor>>(Sensors) ?? []);

    // A read the bridge refuses would record as nothing, and hold the fake to nothing.
    private async Task<JsonNode?> ResultOf(string method)
    {
        var answer = await AnswerOf(method, []);
        Assert.Null(answer["error"]);
        return answer["result"]?.DeepClone();
    }

    private async Task<JsonObject> AnswerOf(string method, JsonArray args)
    {
        var message = new JsonObject { ["id"] = 0, ["method"] = method, ["args"] = args.DeepClone() };
        // The real clock only bounds a call that never answers, which fails the replay with its name instead of hanging.
        var answer = await BridgeCalls.AnswerAsync(_bridge, message.ToJsonString(), _ => { })
            .WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
        return JsonNode.Parse(answer)?.AsObject() ?? [];
    }
}
