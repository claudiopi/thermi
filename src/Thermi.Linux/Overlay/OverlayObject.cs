using Thermi.App.Gestures;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;

namespace Thermi.Linux.Overlay;

/// <summary>What the running overlay does for its own programs on the bus: each on the GLib main loop's thread.</summary>
/// <param name="HotkeyStatus">Which hotkeys the desktop refused, as <see cref="Core.Hotkeys.Status"/> says it.</param>
/// <param name="State">What it tells agents.</param>
/// <param name="Heard">A message of the settings window's, Core's payload in base64, and who on the bus sent it.</param>
/// <param name="Launch">Another start of thermi's ask, with the token the desktop gave that start, or empty.</param>
/// <param name="Game">
/// The process of the game it picked, or below 0 why the desktop tells no window in front
/// (<see cref="App.Sensors.GameFeed.Answer"/>), or null for none.
/// </param>
internal sealed record OverlayAnswers(
    Func<long> HotkeyStatus, Func<OverlayState> State, Action<string, string> Heard, Action<string, LaunchAsk> Launch, Func<int?> Game);

/// <summary>
/// What the running overlay answers its own programs on the session's bus, under its name <see cref="ShellLink.Name"/>:
/// the settings window asks it which hotkeys the desktop refused, as Windows' asks the overlay's hidden window, and tells
/// it each message of their link; <c>thermi-cli</c> and the window's map ask its <see cref="OverlayState"/>, and both the
/// game it picked, as only it may ask the desktop; and a second start of thermi asks it what the start asks, as Windows'
/// second start does. The overlay's actions keep
/// <see cref="ShellLink.ObjectPath"/>, which GDBus serves itself.
/// </summary>
internal sealed class OverlayObject(OverlayAnswers answers) : IBusObject
{
    public const string Path = ShellLink.ObjectPath + "/Overlay";

    public const string Name = "io.github.claudiopi.thermi.Overlay";

    public const string HotkeyStatus = "HotkeyStatus";

    public const string State = "State";

    public const string Message = "Message";

    public const string Launch = "Launch";

    public const string Game = "Game";

    private static readonly BusInterface Shape = new(
        Name, [(HotkeyStatus, "", "x"), (State, "", OverlayState.Arguments), (Message, "s", ""), (Launch, "ss", ""), (Game, "", "i")], [], []);

    public BusInterface Interface => Shape;

    public GLib.Variant Property(string name) => throw new ArgumentException($"{Name} has no property {name}.", nameof(name));

    public GLib.Variant? Call(string method, GLib.Variant args, string caller)
    {
        switch (method)
        {
            case State:
                return answers.State().Variant();
            case Message:
                answers.Heard(args.GetChildValue(0).GetString(out _), caller);
                return null;
            case Game:
                return GLib.Variant.NewTuple([GLib.Variant.NewInt32(answers.Game() ?? 0)]);
            case Launch:
                answers.Launch(args.GetChildValue(0).GetString(out _), AskOf(args.GetChildValue(1).GetString(out _)));
                return null;
            default:
                return GLib.Variant.NewTuple([GLib.Variant.NewInt64(answers.HotkeyStatus())]);
        }
    }

    // Only an ask's own name: Enum.Parse would take a number or a list of names too, which no start of thermi sends.
    private static LaunchAsk AskOf(string name) =>
        Enum.GetNames<LaunchAsk>().Contains(name, StringComparer.Ordinal)
            ? Enum.Parse<LaunchAsk>(name)
            : throw new ArgumentException($"{Name} knows no ask {name}.", nameof(name));
}
