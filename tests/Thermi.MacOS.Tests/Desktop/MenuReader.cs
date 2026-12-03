using System.Globalization;
using Thermi.Core.Tray;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// A menu thermi has open, as thermi tells it under <c>--trace</c>: how many entries it holds once it takes the keys, and
/// whether an entry closed it. A person's keys choose an entry, ↓ to it and Return, and Esc closes it, sent to thermi itself:
/// macOS routes keys to the app in front, which thermi is while its menu is open, though one in a few never came on the CI's
/// runner. System Events finds none of the menus macOS 26 draws for an app.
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
    /// person's keys do: ↓ once for each up to it, and Return; once the menu closed with it. The first ↓ goes alone, and
    /// the rest once thermi says it highlighted the first entry, which tells the menu takes the keys.
    /// </summary>
    public static async Task ChooseAsync(OwnSession session, SessionProcess thermi, int index, CancellationToken cancel)
    {
        var first = Traced.NextAsync(thermi.Error, Traced.MenuHighlights, cancel);
        await Input.KeysAsync(session, thermi.Id, [Input.Down], cancel).ConfigureAwait(false);
        await first.ConfigureAwait(false);
        var closed = Traced.NextAsync(thermi.Error, Traced.MenuClosed, cancel);
        await Input.KeysAsync(session, thermi.Id, [.. Enumerable.Repeat(Input.Down, index), Input.Return], cancel).ConfigureAwait(false);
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
        await Input.KeysAsync(session, thermi.Id, [Input.Escape], cancel).ConfigureAwait(false);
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
}
