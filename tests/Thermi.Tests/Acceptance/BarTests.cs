using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Thermi.Core.Bars;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Acceptance;

/// <summary>thermi in a status bar (<c>docs/specs/021-bar/spec.md</c>): an overlay as it shows now, a line a second.</summary>
public sealed class BarTests
{
    private const string Markup = "<b>A&B</b>";

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public enum Shape
    {
        Warning,
        Critical,
        Markup,
        Broken,
        NoSuchOverlay,
        SecondOverlay,
        NoOverlays,
    }

    [Theory]
    [InlineData(Shape.Warning, "warning")]
    [InlineData(Shape.Critical, "critical")]
    [InlineData(Shape.Markup, "normal")]
    [InlineData(Shape.Broken, "critical")]
    [InlineData(Shape.NoSuchOverlay, "normal")]
    [InlineData(Shape.SecondOverlay, "normal")]
    [InlineData(Shape.NoOverlays, "normal")]
    public void TheBarLineIsTheOverlayAsItShows(Shape shape, string level)
    {
        var (config, problem) = Shaped(shape);
        var overlay = shape switch
        {
            Shape.NoSuchOverlay => 5,
            Shape.SecondOverlay => 1,
            Shape.Warning or Shape.Critical or Shape.Markup or Shape.Broken or Shape.NoOverlays or _ => 0,
        };
        var input = new TrayInput(TestRecordings.Read(TestRecordings.Admin), ServiceState.Running, English, Texts.English, false, "") { Os = HostOs.Windows };

        var line = BarLine.Of(config, overlay, input, problem);
        var json = JsonNode.Parse(line.Json())!;

        var shown = overlay < config.Overlays.Count ? overlay : 0;
        IReadOnlyList<OverlayItem> items = config.Overlays.Count == 0 ? [] : ThermiMark.Overlay(config, shown, input).WithProblem(problem, Texts.English);
        var style = config.Overlays.Count == 0 ? null : config.Overlays[shown].Style;
        var pills = style is null ? 0 : OverlayLayout.Groups(items, style.Layout, !style.NoLabels).Count;
        Assert.Equal(pills, line.Text.Split("  ", StringSplitOptions.RemoveEmptyEntries).Length);
        var at = 0;
        foreach (var item in items)
        {
            at = line.Text.IndexOf(item.Value, at, StringComparison.Ordinal);
            Assert.True(at >= 0, $"{item.Value} is not in order in {line.Text}");
            at += item.Value.Length;
        }

        Assert.Equal((level, level), ((string)json["class"]!, (string)json["alt"]!));
        var tips = WebUtility.HtmlDecode((string)json["tooltip"]!).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(items.Select(item => item.Level), tips.Select(Said));
        Assert.Equal(WebUtility.HtmlDecode((string)json["text"]!), line.Text);
        Assert.Equal(shape == Shape.Markup, line.Text.Contains(Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("<", (string)json["text"]!, StringComparison.Ordinal);
        Assert.DoesNotContain("<", (string)json["tooltip"]!, StringComparison.Ordinal);
    }

    // The service answers three seconds, goes quiet, is not there at the next ask, and answers again, twice; Waybar gives no
    // stdin and quits after twelve lines. The bar shows the second overlay, the lowest CPU load it read, which turns critical
    // as the person sets a threshold while the third connection answers.
    [Fact]
    public async Task TheBarOutlivesTheServiceAndItsStdin()
    {
        var series = TestRecordings.Series(TestRecordings.CpuLoad).Take(3).ToList();
        using var rig = new AgentRig { StdinClosed = true, StdoutLines = 12 };
        var load = OverlayConfig.DefaultItems[2] with { Stat = ItemStat.Min };
        var first = new ThermiConfig().Overlays[0];
        var config = new ThermiConfig { Overlays = [first, first with { Items = [load] }] };
        rig.Folder.Write(ThermiConfigJson.Write(config));
        var critical = config with { Overlays = [first, first with { Items = [load with { Threshold = new Threshold(critical: 1) }] }] };
        var connections = 0;
        rig.Sensors = () =>
        {
            if (++connections == 3)
            {
                rig.Folder.Write(ThermiConfigJson.Write(critical));
            }

            return connections == 2 ? new RecordedFeed([], ServiceState.Stopped) : new RecordedFeed(series, pace: rig.Folder.Clock);
        };

        var end = await rig.RunAsync("bar", "--overlay", "1");

        var lines = end.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.Equal((0, 12), (end.Exit, lines.Count));
        string[] classes =
            ["normal", "normal", "normal", "stopped", "stopped", "critical", "critical", "critical", "stopped", "critical", "critical", "critical"];
        Assert.Equal(classes, lines.Select(line => (string)line["class"]!));
        Assert.Single(lines.Where(line => (string)line["class"]! != BarLine.Stopped).Select(line => (string)line["text"]!).Distinct());
        Assert.All(
            lines.Where(line => (string)line["class"]! == BarLine.Stopped),
            line => Assert.Contains(Texts.English.Of(OverlayText.SensorsStopped), (string)line["text"]!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheBarWritesPlainLines()
    {
        var admin = TestRecordings.Read(TestRecordings.Admin);
        using var rig = new AgentRig { StdinClosed = true, StdoutLines = 2 };
        rig.Folder.Write(ThermiConfigJson.Write(Shaped(Shape.Markup).Config));
        rig.Sensors = () => new RecordedFeed([admin, admin], pace: rig.Folder.Clock);

        var plain = await rig.RunAsync("bar", "--plain");
        var json = await rig.RunAsync("bar");

        var texts = json.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => WebUtility.HtmlDecode((string)JsonNode.Parse(line)!["text"]!));
        Assert.Equal(texts, plain.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(Markup, plain.Out, StringComparison.Ordinal);
    }

    private static (ThermiConfig Config, ConfigProblem? Problem) Shaped(Shape shape)
    {
        var config = new ThermiConfig();
        var items = config.Overlays[0].Items;
        ItemConfig first = shape switch
        {
            Shape.Warning => items[0] with { Threshold = new Threshold(warning: 1) },
            Shape.Critical => items[0] with { Threshold = new Threshold(critical: 1) },
            Shape.Markup => items[0] with { Label = Markup },
            Shape.Broken or Shape.NoSuchOverlay or Shape.SecondOverlay or Shape.NoOverlays or _ => items[0],
        };
        var shaped = config with { Overlays = [config.Overlays[0] with { Items = [first, .. items.Skip(1)] }] };
        if (shape == Shape.SecondOverlay)
        {
            shaped = shaped with { Overlays = [shaped.Overlays[0], shaped.Overlays[0] with { Items = [items[1]] }] };
        }

        if (shape == Shape.NoOverlays)
        {
            shaped = shaped with { Overlays = [] };
        }

        return (shaped, shape == Shape.Broken ? ConfigProblem.Broken("broken") : null);
    }

    // The level a tooltip's line says after its value, as the tray says it.
    private static Level Said(string tip) =>
        tip.EndsWith(Texts.English.Of(TrayText.Critical), StringComparison.Ordinal) ? Level.Critical
        : tip.EndsWith(Texts.English.Of(TrayText.Warning), StringComparison.Ordinal) ? Level.Warning
        : Level.Normal;
}
