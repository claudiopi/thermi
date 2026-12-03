using System.Globalization;
using Thermi.Core.Tray;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// A menu thermi has open, as thermi tells it under <c>--trace</c>: how many entries it holds once it takes the keys, and
/// whether an entry closed it. A person's keys choose an entry, ↓ to it and Return, and Esc closes it, sent to thermi itself,
/// which is in front while its menu is open, one at a time. System Events finds none of the menus macOS 26 draws for an app.
/// </summary>
internal static class MenuReader
{
    // What thermi says of a menu an entry closed.
    private const string Chosen = "chosen";

    /// <summary>The menu <paramref name="click"/> opens, once it takes the keys: how many entries it holds, separators counted out.</summary>
    public static async Task<int> OpensAsync(SessionProcess thermi, Func<Task> click, CancellationToken cancel)
    {
        var opens = Traced.NextAsync(thermi.Error, Traced.MenuOpens, cancel);
        await click().ConfigureAwait(false);
        return int.Parse((await opens.ConfigureAwait(false)).About, CultureInfo.InvariantCulture);
    }

    /// <summary>Chooses the entry of <paramref name="rows"/>, Core's rows of the menu open, that does <paramref name="entry"/>.</summary>
    public static Task ChooseAsync(OwnSession session, SessionProcess thermi, IReadOnlyList<MenuRow> rows, MenuEntry entry, CancellationToken cancel)
    {
        var at = rows.ToList().FindIndex(row => row.Entry == entry);
        return at < 0
            ? throw new InvalidOperationException($"Core's rows hold no {entry}.")
            : ChooseAsync(session, thermi, rows.Take(at).Count(row => !row.Heading), cancel);
    }

    /// <summary>
    /// Chooses the entry at <paramref name="index"/> of those the menu open lets be chosen, its headings counted out, as a
    /// person's keys do: ↓ once for each up to it, and Return; once the menu closed with it. Each key goes once thermi says
    /// the menu took the one before, as keys sent to a process at once fill its queue, which drops the rest.
    /// </summary>
    public static async Task ChooseAsync(OwnSession session, SessionProcess thermi, int index, CancellationToken cancel)
    {
        for (var down = 0; down <= index; down++)
        {
            await DownAsync(session, thermi, cancel).ConfigureAwait(false);
        }

        var closed = Traced.NextAsync(thermi.Error, Traced.MenuClosed, cancel);
        await Input.KeyAsync(session, Input.Return, cancel, pid: thermi.Id).ConfigureAwait(false);
        var how = (await closed.ConfigureAwait(false)).About;
        if (how != Chosen)
        {
            throw new InvalidOperationException($"thermi's menu closed with entry {index} not chosen: {how}.");
        }
    }

    /// <summary>Esc on the menu open, once thermi says it closed: whether it closed with no entry chosen.</summary>
    public static async Task<bool> EscapedAsync(OwnSession session, SessionProcess thermi, CancellationToken cancel)
    {
        var closed = Traced.NextAsync(thermi.Error, Traced.MenuClosed, cancel);
        await Input.KeyAsync(session, Input.Escape, cancel, pid: thermi.Id).ConfigureAwait(false);
        return (await closed.ConfigureAwait(false)).About != Chosen;
    }

    /// <summary>Where the menu thermi has open is on the screen, in points from the main monitor's top left: its window at the menus' level.</summary>
    public static async Task<Area> BoundsAsync(OwnSession session, SessionProcess thermi, CancellationToken cancel)
    {
        var windows = await Screen.WindowsAsync(session, thermi.Id, cancel).ConfigureAwait(false);
        var menus = windows.Where(window => window.Level == Screen.PopUpMenuLevel).ToList();
        return menus.Count == 1
            ? new Area(menus[0].Bounds.X, menus[0].Bounds.Y, menus[0].Bounds.Width, menus[0].Bounds.Height)
            : throw new InvalidOperationException($"thermi has {menus.Count} menus on the screen, of its windows {string.Join(", ", windows)}.");
    }

    // ↓, once the menu highlighted the next entry. One it never took fails with the screen kept and the app in front named,
    // which tell what took it instead.
    private static async Task DownAsync(OwnSession session, SessionProcess thermi, CancellationToken cancel)
    {
        var highlighted = Traced.NextAsync(thermi.Error, Traced.MenuHighlights, cancel);
        await Input.KeyAsync(session, Input.Down, cancel, pid: thermi.Id).ConfigureAwait(false);
        try
        {
            await highlighted.ConfigureAwait(false);
        }
        catch (TimeoutException lost)
        {
            _ = await Screen.CaptureAsync(session, (0, 0, 1, 1), CancellationToken.None).ConfigureAwait(false);
            var front = await Screen.FrontAsync(session, CancellationToken.None).ConfigureAwait(false);
            var again = await TakesAsync(session, thermi, thermi.Id).ConfigureAwait(false);
            var routed = await TakesAsync(session, thermi, 0).ConfigureAwait(false);
            throw new TimeoutException(
                $"thermi's menu took no ↓, with the app of pid {front} in front; a ↓ sent to thermi after it was taken: {again}, "
                + $"and one the window server routed: {routed}.",
                lost);
        }
    }

    // Whether the menu takes a ↓ sent to the process of pid, or routed by the window server for none, within a few seconds.
    private static async Task<bool> TakesAsync(OwnSession session, SessionProcess thermi, int pid)
    {
        using var awhile = new CancellationTokenSource(TimeSpan.FromSeconds(10), TimeProvider.System);
        var highlighted = Traced.NextAsync(thermi.Error, Traced.MenuHighlights, awhile.Token);
        await Input.KeyAsync(session, Input.Down, CancellationToken.None, pid: pid).ConfigureAwait(false);
        try
        {
            await highlighted.ConfigureAwait(false);
            return true;
        }
        catch (Exception missed) when (missed is OperationCanceledException or TimeoutException)
        {
            return false;
        }
    }
}
