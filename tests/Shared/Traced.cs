using System.Globalization;
using System.Text.RegularExpressions;

namespace Thermi.Tests.Shared;

/// <summary>
/// A line thermi writes on its standard error under <c>--trace</c> once a thing a test waits for has happened: its time on
/// the system's monotonic clock, in seconds, the event's name, and what it is about, as <c>812.034 window-shown cpu.load</c>.
/// A test arms the wait before what makes the event, so the line cannot pass unseen, and never waits for a time; lines of
/// another shape are thermi's own log, and no event.
/// </summary>
internal sealed partial record Traced(double At, string Event, string About)
{
    /// <summary>
    /// thermi took the service's next second and painted what it shows for it, the overlays' and the icons': once a second,
    /// whether an overlay is on screen or not, so a test counts thermi's own seconds.
    /// </summary>
    public const string Paint = "paint";

    /// <summary>
    /// Every overlay that is not hidden is on screen as painted: once as thermi starts, when none shows too, and each time
    /// they come back after <see cref="Hidden"/>.
    /// </summary>
    public const string Shown = "shown";

    /// <summary>The overlays went off the screen: Hide overlays, or the toggle hotkey.</summary>
    public const string Hidden = "hidden";

    /// <summary>One change of the settings is saved and on screen, wherever it came from; a notch of the wheel that resizes is one.</summary>
    public const string EditApplied = "edit-applied";

    /// <summary>An edit of the settings window's is on screen, before its write lands, which <see cref="EditApplied"/> says.</summary>
    public const string EditShown = "edit-shown";

    /// <summary>A hold lifted a pill or an item, which follows the pointer from now on.</summary>
    public const string Lifted = "lifted";

    /// <summary>A drag or a hold ended, let go or taken back with Esc, and what it left is saved and on screen.</summary>
    public const string Dropped = "dropped";

    /// <summary>An overlay with Fade near the pointer reached its faded look.</summary>
    public const string Faded = "faded";

    /// <summary>A value's tooltip is on screen.</summary>
    public const string TipShown = "tip-shown";

    /// <summary>The value's tooltip on screen went.</summary>
    public const string TipGone = "tip-gone";

    /// <summary>What is busiest on the CPU was read, while a value is critical, about the program's name, or about none.</summary>
    public const string Busiest = "busiest";

    /// <summary>The game whose frames FPS shows changed, about its process id, or about nothing as none is.</summary>
    public const string Game = "game";

    /// <summary>The settings window showed or came to the front, about the item it shows, or about nothing.</summary>
    public const string WindowShown = "window-shown";

    /// <summary>On a Mac, the settings window heard which hotkeys the overlay could not take, about its status as a number.</summary>
    public const string HotkeyStatus = "hotkey-status";

    /// <summary>On a Mac, the overlay let its hotkeys rest while a hotkey's row records, about <c>on</c>, or took them again, about <c>off</c>.</summary>
    public const string HotkeysRest = "hotkeys-rest";

    /// <summary>
    /// On a Mac, thermi heard the pointer move, and each overlay takes it there or lets it through: an overlay takes a press
    /// only over what it draws, so a press before this line reaches what is under it. About where it is, in points from the
    /// main monitor's top left: x,y, then <c>takes</c> where an overlay takes it, which the window server does a moment
    /// later: until then a press there still reaches what is under the overlay.
    /// </summary>
    public const string Pointer = "pointer";

    /// <summary>
    /// On a Mac, an overlay's menu, or one of thermi's items' in the menu bar, is in place with thermi in front, so the keys
    /// reach it, about how many entries it holds, separators counted out.
    /// </summary>
    public const string MenuOpens = "menu-opens";

    /// <summary>On a Mac, the menu open closed, about whether an entry was chosen: <c>chosen</c> or <c>none</c>.</summary>
    public const string MenuClosed = "menu-closed";

    /// <summary>On a Mac, an entry of the menu open is highlighted, about its place among the entries, separators counted out, from 0.</summary>
    public const string MenuHighlights = "menu-highlights";

    /// <summary>
    /// The GNOME Shell extension's fix the settings window offers, about its name, or about none: as it first shows, and
    /// each time the fix changes after.
    /// </summary>
    public const string ExtensionFix = "extension-fix";

    /// <summary>The extension the package put in place stayed unread after GNOME's install, about where it was told.</summary>
    public const string ExtensionUnread = "extension-unread";

    /// <summary>A hotkey thermi could not take, as another program holds it, about its role as the settings name it.</summary>
    public const string HotkeyRefused = "hotkey-refused";

    /// <summary>The desktop gave none of the hotkeys: it has no way to give them, or the person said no.</summary>
    public const string HotkeysRefused = "hotkeys-refused";

    /// <summary>
    /// On X11, the window manager asked one of thermi's windows to close, as a pager or a task switcher does, which quits
    /// thermi.
    /// </summary>
    public const string CloseAsked = "close-asked";

    /// <summary>
    /// On Linux, the desktop answered for the settings' last hotkeys: it gave those it gave, refused the rest, or failed, which
    /// the next paint asks again. From then a press of each it gave reaches thermi; on a portal's desktop, which asks the
    /// person first, a press before its answer reaches no one.
    /// </summary>
    public const string HotkeysTaken = "hotkeys-taken";

    /// <summary>
    /// The <paramref name="count"/>th <paramref name="name"/> that <paramref name="stream"/> writes from this call on: armed
    /// at once, before the call returns.
    /// </summary>
    public static async Task<Traced> NextAsync(Lines stream, string name, CancellationToken cancel, int count = 1) =>
        Of(await stream.NextAsync(line => Of(line)?.Event == name, $"\"<at> {name}\"", cancel, count).ConfigureAwait(false))!;

    /// <summary>The first <paramref name="name"/> <paramref name="stream"/> ever wrote, or writes next: what a program says as it starts.</summary>
    public static async Task<Traced> FirstAsync(Lines stream, string name, CancellationToken cancel) =>
        Of(await stream.FirstAsync(line => Of(line)?.Event == name, $"\"<at> {name}\"", cancel).ConfigureAwait(false))!;

    public static Traced? Of(string line) => Line().Match(line) is { Success: true } match
        ? new Traced(double.Parse(match.Groups["at"].Value, CultureInfo.InvariantCulture), match.Groups["event"].Value, match.Groups["about"].Value)
        : null;

    [GeneratedRegex(@"^(?<at>\d+\.\d+) (?<event>[a-z]+(-[a-z]+)*)( (?<about>\S.*))?$", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Line();
}
