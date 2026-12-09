using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using Thermi.App.Gestures;
using Thermi.Core.Bridge;
using Thermi.Core.Messages;
using Thermi.Core.Processes;

namespace Thermi.Cli.Commands;

/// <summary>
/// The overlay, with no command: what the desktop starts at sign-in; or <c>thermi show</c> and <c>thermi hide</c>, whose
/// <see cref="Ask"/> the overlay already running answers, as it answers a plain start.
/// </summary>
internal sealed record OverlayRequest(bool Trace) : IThermiRequest
{
    public LaunchAsk Ask { get; init; }

    /// <summary>A plain start from thermi's icon, which shows what was hidden where it starts the overlay.</summary>
    public bool FromIcon { get; init; }
}

/// <summary>
/// <c>thermi settings [--overlay n] [--item id | --size | --processes cpu|memory | --about | --welcome]</c>: the window, on an
/// overlay counted from 1, or 0 for none, and an item to select, the overlay's Size row, the busiest processes or About; or
/// on the welcome, as thermi's first start opens it.
/// </summary>
internal sealed record SettingsRequest(int Overlay, bool Trace, bool Pseudo) : IThermiRequest
{
    public string? Item { get; init; }

    /// <summary>What the window opens on past the overlay, as a pick of the desktop would ask: the item, its Size row, the busiest or About.</summary>
    public SelectHow How { get; init; } = SelectHow.DoubleClick;

    public bool Welcome { get; init; }

    /// <summary>Where the window opens, an overlay counted from 0, as a pick of the desktop asks; null for wherever it is.</summary>
    public DesktopPickEventArgs? Pick => DesktopPickEventArgs.Asked(Overlay, Item, How);
}

/// <summary>
/// <c>thermi preview &lt;snapshot&gt; &lt;png&gt; [scale] [settings] [--icon id]</c>: the overlay painted from a saved
/// snapshot, or the last of a series with its graphs, never shown; or one tray icon, an item's or thermi's own.
/// </summary>
internal sealed record PreviewRequest(string Snapshot, string Png, float Scale, string? SettingsPath) : IThermiRequest
{
    /// <summary>The tray icon painted in place of the overlay, by its <see cref="Core.Tray.TrayIcon.Name"/> or its item's id.</summary>
    public string? Icon { get; init; }
}

/// <summary>
/// <c>thermi</c>'s command line on every OS, parsed before anything else runs: the overlay, <c>show</c> and <c>hide</c>, the
/// settings window, the preview, <c>cpu-load</c> and the agents' commands, and a host's own commands beside them.
/// Numbers are read in the invariant culture, so a scale of 1.5 means the same in every language.
/// </summary>
internal static class ThermiCommandLine
{
    public const string TraceOption = "--trace";

    public const string OverlayOption = "--overlay";

    public const string ItemOption = "--item";

    public const string SizeOption = "--size";

    public const string WelcomeOption = "--welcome";

    public const string ProcessesOption = "--processes";

    public const string AboutOption = "--about";

    public const string FansOption = "--fans";

    public const string PseudoOption = "--pseudo";

    /// <summary>
    /// The request, or null with <paramref name="errors"/> saying why the arguments make no sense, as System.CommandLine
    /// or <paramref name="refused"/> finds; <paramref name="own"/> are the host's commands and the requests they make, and
    /// <paramref name="door"/> says <c>thermi-cli</c> was started.
    /// </summary>
    public static IThermiRequest? Parse(
        IReadOnlyList<string> args,
        IReadOnlyDictionary<Command, Func<ParseResult, IThermiRequest>> own,
        Func<ParseResult, IEnumerable<string>> refused,
        bool door,
        out IReadOnlyList<string> errors)
    {
        var trace = new Option<bool>(TraceOption) { Recursive = true, Description = "Logs each paint, input and the window's first frame too." };

        var pseudo = new Option<bool>(PseudoOption) { Recursive = true, Hidden = true };
        var icon = new Option<bool>(Launches.IconOption) { Hidden = true };
        var root = new RootCommand("thermi: a light, always-on-top hardware monitor.") { trace, pseudo, icon };
        var (cpuLoad, load) = CpuLoadCommand.Create();
        var requests = new Dictionary<Command, Func<ParseResult, IThermiRequest>>
        {
            [Settings(trace, pseudo, door, out var settings)] = settings,
            [Preview(out var preview)] = preview,
            [cpuLoad] = load,
            [Ask(Launches.ShowCommand, "Shows the overlays that are hidden, or starts thermi.", LaunchAsk.Show, trace, door, out var show)] = show,
            [Ask(Launches.HideCommand, "Hides the overlays of the thermi that runs.", LaunchAsk.Hide, trace, door, out var hide)] = hide,
        };
        foreach (var (command, request) in own)
        {
            requests[command] = request;
        }

        foreach (var command in requests.Keys)
        {
            root.Subcommands.Add(command);
        }

        return AgentCommandLine.Parse(root, requests, args, refused, Overlay, out errors);

        IThermiRequest Overlay(ParseResult parsed)
        {
            return new OverlayRequest(parsed.GetValue(trace)) { FromIcon = parsed.GetValue(icon) };
        }
    }

    // thermi-cli starts no overlay and no window, so its help lists none of their commands, which it answers with its help.
    private static Command Settings(Option<bool> trace, Option<bool> pseudo, bool door, out Func<ParseResult, IThermiRequest> request)
    {
        var overlay = new Option<int>(OverlayOption)
        {
            Description = "The overlay to edit, counted from 1.",
            CustomParser = AgentCommandLine.Whole(1, int.MaxValue),
        };
        var item = new Option<string?>(ItemOption) { Description = "The id of the item to select." };
        var size = new Option<bool>(SizeOption) { Description = "Goes to the overlay's Size row." };
        var processes = new Option<ProgramSort?>(ProcessesOption) { Description = "Goes to the busiest processes, by cpu or memory." };
        processes.AcceptOnlyFromAmong("cpu", "memory");

        var welcome = new Option<bool>(WelcomeOption) { Hidden = true };
        var about = new Option<bool>(AboutOption) { Hidden = true };
        var fans = new Option<bool>(FansOption) { Hidden = true };
        request = it => new SettingsRequest(it.GetValue(overlay), it.GetValue(trace), it.GetValue(pseudo))
        {
            Item = it.GetValue(item),
            How = it.GetValue(about) ? SelectHow.About : it.GetValue(fans) ? SelectHow.Fans : HowOf(it.GetValue(size), it.GetValue(processes)),
            Welcome = it.GetValue(welcome),
        };
        var window = new Command(Launches.SettingsCommand, "Opens the settings window.") { overlay, item, size, processes, about, fans, welcome };
        window.Hidden = door;
        return window;
    }

    /// <summary>The options of <c>thermi settings</c> that open the window as <paramref name="how"/> asks, past its overlay and item.</summary>
    private static IReadOnlyList<string> OptionsOf(SelectHow how) => how switch
    {
        SelectHow.Size => [SizeOption],
        SelectHow.ProcessesByCpu => [ProcessesOption, "cpu"],
        SelectHow.ProcessesByMemory => [ProcessesOption, "memory"],
        SelectHow.About => [AboutOption],
        SelectHow.Fans => [FansOption],
        SelectHow.Click or SelectHow.DoubleClick or SelectHow.PointIn or SelectHow.PointOut or SelectHow.Restart => [],
        _ => [],
    };

    /// <summary>
    /// <c>thermi settings</c>'s arguments that open the window where <paramref name="at"/> says, an overlay counted from 0,
    /// with the <c>--trace</c> and <c>--pseudo</c> of <paramref name="keeping"/>, as a window that comes back keeps its own.
    /// </summary>
    public static IReadOnlyList<string> SettingsArgs(DesktopPickEventArgs at, IEnumerable<string>? keeping = null) =>
    [
        Launches.SettingsCommand, OverlayOption, (at.Overlay + 1).ToString(CultureInfo.InvariantCulture),
        .. at.Item is { } item ? [ItemOption, item] : Array.Empty<string>(),
        .. OptionsOf(at.How),
        .. (keeping ?? []).Where(arg => arg is TraceOption or PseudoOption).Distinct(),
    ];

    private static SelectHow HowOf(bool size, ProgramSort? processes) =>
        size ? SelectHow.Size
        : processes == ProgramSort.Cpu ? SelectHow.ProcessesByCpu
        : processes == ProgramSort.Memory ? SelectHow.ProcessesByMemory
        : SelectHow.DoubleClick;

    // The entries of thermi's own icon beside its window, which the overlay that runs does.
    private static Command Ask(
        string name, string description, LaunchAsk ask, Option<bool> trace, bool door, out Func<ParseResult, IThermiRequest> request)
    {
        request = it => new OverlayRequest(it.GetValue(trace)) { Ask = ask };
        return new Command(name, description) { Hidden = door };
    }

    // A saved snapshot's picture into a PNG file; with none named, the agents' picture of the readings now, whose options it
    // takes, so thermi and thermi-cli have one preview.
    private static Command Preview(out Func<ParseResult, IThermiRequest> request)
    {
        var snapshot = new Argument<FileInfo>("snapshot")
        {
            Arity = ArgumentArity.ZeroOrOne,
            Description = "A snapshot saved with thermi-sensors --dump, or a series saved with --seconds; an empty file paints the sensors "
                + "stopped, and none the readings of now.",
        }.AcceptExistingOnly();
        var png = new Argument<string>("png") { Arity = ArgumentArity.ZeroOrOne, Description = "Where the picture goes." };
        var scale = new Argument<float>("scale") { Arity = ArgumentArity.ZeroOrOne, CustomParser = AgentCommandLine.Scale, DefaultValueFactory = _ => 1 };

        // A settings file that is not there paints the defaults, and is not created.
        var file = new Argument<string?>("settings") { Arity = ArgumentArity.ZeroOrOne, Description = "A settings file other than the user's." };
        var icon = new Option<string?>("--icon")
        {
            Description = "Paints thermi's own tray icon for \"thermi\", or an item's for \"item:\" and its id, or its id alone.",
        };
        var preview = new Command("preview", "Paints an overlay for a saved snapshot into a PNG, without showing it, or as it draws the readings now.")
        {
            snapshot, png, scale, file, icon, AgentCommandLine.PreviewOverlay, AgentCommandLine.PreviewScale,
        };
        preview.Validators.Add(result => OfSaved(result, snapshot, png, icon));
        request = it => it.GetValue(snapshot) is { } saved
            ? new PreviewRequest(saved.FullName, it.GetValue(png)!, it.GetValue(scale), it.GetValue(file)) { Icon = it.GetValue(icon) }
            : AgentCommandLine.Previewed(it);
        return preview;
    }

    // A saved snapshot's picture goes into its png, at the scale after it, as its tray icon may; the options are those of
    // the picture of now.
    private static void OfSaved(CommandResult result, Argument<FileInfo> snapshot, Argument<string> png, Option<string?> icon)
    {
        if (result.GetResult(snapshot) is not { Tokens.Count: > 0 })
        {
            if (result.GetResult(icon) is { Implicit: false })
            {
                result.AddError("--icon paints a saved snapshot's tray icon, which needs the snapshot and its png.");
            }

            return;
        }

        if (result.GetResult(png) is not { Tokens.Count: > 0 })
        {
            result.AddError("A saved snapshot's picture needs the png it goes to.");
        }

        if (result.GetResult(AgentCommandLine.PreviewOverlay) is { Implicit: false } || result.GetResult(AgentCommandLine.PreviewScale) is { Implicit: false })
        {
            result.AddError("--overlay and --scale paint the readings of now; a saved snapshot's scale follows its png.");
        }
    }
}
