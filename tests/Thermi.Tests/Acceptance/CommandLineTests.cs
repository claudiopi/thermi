using System.CommandLine;
using Thermi.App.Gestures;
using Thermi.Cli.Commands;
using Thermi.Core.Messages;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// What <c>thermi</c> makes of its arguments on every OS, read before anything runs: arguments that make no sense are
/// null, which exits with 2.
/// </summary>
public sealed class CommandLineTests
{
    // A snapshot that exists, since a preview refuses one that does not.
    private static readonly string Snapshot = TestRecordings.Path(TestRecordings.Admin);

    [Theory]
    [InlineData(new string[0], 0)]
    [InlineData(new[] { "--overlay", "2" }, 2)]
    [InlineData(new[] { "--overlay", "0" }, null)]
    [InlineData(new[] { "--overlay", "two" }, null)]
    [InlineData(new[] { "--overlay" }, null)]
    [InlineData(new[] { "--other" }, null)]
    [InlineData(new[] { "--overlay", "2", "extra" }, null)]
    [InlineData(new[] { "--processes", "name" }, null)]
    public void SettingsTakesAnOverlayCountedFromOne(string[] args, int? overlay)
    {
        var request = Parse(["settings", .. args], out var errors);

        Assert.Equal(overlay, (request as SettingsRequest)?.Overlay);
        Assert.Equal(overlay is null, request is null);
        Assert.Equal(overlay is null, errors.Count > 0);
    }

    // What a host asks the window to open on, past its overlay and item, comes back from the options it passes.
    [Theory]
    [InlineData(SelectHow.DoubleClick)]
    [InlineData(SelectHow.Size)]
    [InlineData(SelectHow.ProcessesByCpu)]
    [InlineData(SelectHow.ProcessesByMemory)]
    public void SettingsOpensOnWhatTheHostAsks(SelectHow how)
    {
        var request = Parse(["settings", .. ThermiCommandLine.OptionsOf(how)], out var errors);

        Assert.Empty(errors);
        Assert.Equal(how, Assert.IsType<SettingsRequest>(request).How);
    }

    // Without --trace the debug events are left out; the option goes before or after the command.
    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--trace" }, true)]
    public void TheOverlayRunsWithNoCommand(string[] args, bool trace)
    {
        Assert.Equal(new OverlayRequest(trace), Parse(args, out _));
        Assert.Equal(new SettingsRequest(2, trace, Pseudo: false), Parse(["settings", .. args, "--overlay", "2"], out _));
        Assert.Equal(new SettingsRequest(0, trace, Pseudo: false), Parse([.. args, "settings"], out _));
    }

    // A start asks the overlay that runs to show or hide its overlays; one with a word too many makes no sense.
    [Theory]
    [InlineData(new[] { "show" }, false, nameof(LaunchAsk.Show))]
    [InlineData(new[] { "hide", "--trace" }, true, nameof(LaunchAsk.Hide))]
    [InlineData(new[] { "show", "extra" }, false, null)]
    public void ShowAndHideAskTheOverlayThatRuns(string[] args, bool trace, string? ask)
    {
        var expected = ask is null ? null : new OverlayRequest(trace) { Ask = Enum.Parse<LaunchAsk>(ask) };

        Assert.Equal<IThermiRequest?>(expected, Parse(args, out _));
    }

    // The scale is read in the invariant culture, so 1.5 is the same in every language. The settings file may be missing:
    // the preview paints the defaults then, and creates none. With --icon it paints one tray icon, by its item's id.
    [Theory]
    [InlineData(new[] { "o.png" }, 1f, null)]
    [InlineData(new[] { "o.png", "1.5" }, 1.5f, null)]
    [InlineData(new[] { "o.png", "0.25" }, 0.25f, null)]
    [InlineData(new[] { "o.png", "8" }, 8f, null)]
    [InlineData(new[] { "o.png", "2", "c.json", "--icon", "cpu.temperature" }, 2f, "c.json", "cpu.temperature")]
    public void APreviewTakesASnapshotAPngAScaleAndSettings(string[] args, float scale, string? settings, string? icon = null)
    {
        Assert.Equal(new PreviewRequest(Snapshot, "o.png", scale, settings) { Icon = icon }, Parse(["preview", Snapshot, .. args], out _));
    }

    // A saved snapshot's picture needs its png and takes no more than its scale and settings after it, nor the options of
    // the picture of now; a bad scale is the parser's, tested where it lives (AgentCommandTests).
    [Theory]
    [InlineData("o.png", "1", "c.json", "more")]
    [InlineData("o.png", "--scale", "2")]
    [InlineData]
    public void APreviewWithoutItsFilesOrWithTheOptionsOfNowExitsWithTwo(params string[] args)
    {
        Assert.Null(Parse(["preview", Snapshot, .. args], out var errors));
        Assert.NotEmpty(errors);
    }

    // thermi and thermi-cli have one preview: with no snapshot, it is the agents' picture of the readings now, which has no
    // tray icon to paint.
    [Fact]
    public void ThermiAndThermiCliHaveOnePreview()
    {
        var now = Assert.IsType<AgentRequest>(Parse(["preview", "--overlay", "1", "--scale", "2"], out _));
        Assert.Equal((AgentVerb.Preview, 1, 2f), (now.Verb, now.Overlay, now.Scale));
        Assert.Null(Parse(["preview", "--icon", "thermi"], out _));
    }

    // thermi-cli starts no overlay and no window, so its help lists none of their commands, which it answers with its help
    // and 2 as a word it does not know.
    [Fact]
    public void TheCliListsNoneOfTheOverlaysCommands()
    {
        string[] overlays = [Launches.SettingsCommand, Launches.ShowCommand, Launches.HideCommand];

        Assert.Equal(overlays.Order(), Listed(door: false).Intersect(overlays).Order());
        Assert.Empty(Listed(door: true).Intersect(overlays));
    }

    private static IEnumerable<string> Listed(bool door)
    {
        var help = ThermiCommandLine.Parse(["--help"], new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], door, out _);
        var commands = Assert.IsType<BuiltInRequest>(help).Parsed.RootCommandResult.Command.Subcommands;
        return commands.Where(command => !command.Hidden).Select(command => command.Name);
    }

    // Every OS's command line, with no command of a host's own and none it refuses.
    private static IThermiRequest? Parse(IReadOnlyList<string> args, out IReadOnlyList<string> errors) =>
        ThermiCommandLine.Parse(args, new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], door: false, out errors);
}
