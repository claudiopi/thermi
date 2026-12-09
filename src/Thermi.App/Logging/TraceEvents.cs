using System.Globalization;

namespace Thermi.App.Logging;

/// <summary>
/// What <c>--trace</c> writes on the standard error for a test to wait on, one line each: the monotonic clock's seconds,
/// to the millisecond, the event, and what it is about, if anything. Any other line there is the log's, and no event.
/// Without <c>--trace</c> it writes nothing.
/// </summary>
internal sealed class TraceEvents(TimeProvider time, TextWriter? writer)
{
    /// <summary>A second of the service's taken and painted, whether an overlay is on screen or not.</summary>
    public const string Paint = "paint";

    /// <summary>
    /// Every overlay not hidden is on screen as painted: at start, once they show the service's first second or that it is
    /// stopped, and each time they come back after <see cref="Hidden"/>.
    /// </summary>
    public const string Shown = "shown";

    /// <summary>"Hide overlays" or the hotkey took the overlays off the screen.</summary>
    public const string Hidden = "hidden";

    /// <summary>One change of the settings is saved and on screen, wherever it came from.</summary>
    public const string EditApplied = "edit-applied";

    /// <summary>An edit of the settings window's is on screen, before its write lands, which <see cref="EditApplied"/> says.</summary>
    public const string EditShown = "edit-shown";

    /// <summary>A drag or a hold ended, let go or taken back, and what it left is saved and on screen.</summary>
    public const string Dropped = "dropped";

    /// <summary>A hotkey thermi could not take, as another program holds it, about its role as the settings name it.</summary>
    public const string HotkeyRefused = "hotkey-refused";

    /// <summary>The desktop gave none of the hotkeys: it has no way to give them, or the person said no.</summary>
    public const string HotkeysRefused = "hotkeys-refused";

    /// <summary>
    /// On Linux, the desktop answered for the settings' last hotkeys: it gave those it gave, refused the rest, or failed, which
    /// the next paint asks again. From then a press of each it gave reaches thermi; on a portal's desktop, which asks the
    /// person first, a press before its answer reaches no one.
    /// </summary>
    public const string HotkeysTaken = "hotkeys-taken";

    /// <summary>
    /// On X11, the window manager asked one of thermi's windows to close, as a pager or a task switcher does, which quits
    /// thermi.
    /// </summary>
    public const string CloseAsked = "close-asked";

    /// <summary>A hold lifted a pill or an item, which shows where the pointer carries it.</summary>
    public const string Lifted = "lifted";

    /// <summary>An overlay with Fade near the pointer shows at its faded look.</summary>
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

    /// <summary>
    /// On a Mac, thermi heard the pointer move, and each overlay takes it there or lets it through, about where it is: x,y,
    /// then <c>takes</c> where an overlay takes it, which the window server does a moment later.
    /// </summary>
    public const string Pointer = "pointer";

    /// <summary>
    /// On a Mac, an overlay's menu, or one of thermi's items' in the menu bar, is in place with thermi in front, so the keys
    /// reach it, about how many entries it holds, separators counted out.
    /// </summary>
    public const string MenuOpens = "menu-opens";

    /// <summary>On a Mac, the overlay let its hotkeys rest while a hotkey's row records, about <c>on</c>, or took them again, about <c>off</c>.</summary>
    public const string HotkeysRest = "hotkeys-rest";

    /// <summary>On a Mac, the menu open closed, about whether an entry was chosen: <c>chosen</c> or <c>none</c>.</summary>
    public const string MenuClosed = "menu-closed";

    /// <summary>On a Mac, an entry of the menu open is highlighted, about its place among the entries, separators counted out, from 0.</summary>
    public const string MenuHighlights = "menu-highlights";

    /// <summary>
    /// The GNOME Shell extension's fix the settings window offers, about its name, or about none: as it first shows, and
    /// each time the fix changes after.
    /// </summary>
    public const string ExtensionFix = "extension-fix";

    /// <summary>
    /// The GNOME Shell extension the package put in place is still unread after GNOME's install, and was told, about where:
    /// <c>window</c>, by the settings window this start opens, or <c>notice</c>.
    /// </summary>
    public const string ExtensionUnread = "extension-unread";

    /// <summary>
    /// Held while a whole line goes to the standard error, by the trace and by the log's echo alike, so neither lands
    /// inside the other's.
    /// </summary>
    internal static readonly Lock WholeLines = new();

    public TimeProvider Time => time;

    /// <summary>Whether it writes: a process it starts is then traced too, on the same standard error.</summary>
    public bool On => writer is not null;

    /// <summary>Says the game picked, or none.</summary>
    public void WriteGame(int? game) => Write(Game, game?.ToString(CultureInfo.InvariantCulture));

    public void Write(string name, string? about = null)
    {
        if (writer is null)
        {
            return;
        }

        var seconds = (double)time.GetTimestamp() / time.TimestampFrequency;
        var line = string.Create(CultureInfo.InvariantCulture, $"{seconds:F3} {name}{(about is null ? "" : " " + about)}");
        lock (WholeLines)
        {
            writer.WriteLine(line);
            writer.Flush();
        }
    }
}
