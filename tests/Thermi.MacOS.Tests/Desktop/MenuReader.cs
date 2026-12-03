using System.Globalization;
using Thermi.Core.Tray;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// A menu thermi has open, as thermi tells it under <c>--trace</c>: how many entries it holds once AppKit tracks it, and
/// whether an entry closed it. A person's keys choose an entry, ↓ to it and Return, and Esc closes it, as thermi is in front
/// while its menu is open; System Events finds none of the menus macOS 26 draws for an app.
/// </summary>
internal static class MenuReader
{
    // Lists the windows at a level of the window server's, whichever app's, front to back, each its bounds in points from
    // the top left: the list says that much of every window with no permission.
    private const string Listed = """
        ObjC.import('CoreGraphics');
        function run([level]) {
          return ObjC.deepUnwrap(ObjC.castRefToObject($.CGWindowListCopyWindowInfo(1, 0)))
            .filter(window => window.kCGWindowLayer === Number(level))
            .map(({ kCGWindowBounds: b }) => [b.X, b.Y, b.Width, b.Height].join(' ')).join('\n');
        }
        """;

    // What thermi says of a menu an entry closed.
    private const string Chosen = "chosen";

    /// <summary>The menu <paramref name="click"/> opens, once AppKit tracks it: how many entries it holds, separators counted out.</summary>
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
    /// person's keys do: ↓ once for each up to it, and Return; once the menu closed with it.
    /// </summary>
    public static async Task ChooseAsync(OwnSession session, SessionProcess thermi, int index, CancellationToken cancel)
    {
        var closed = Traced.NextAsync(thermi.Error, Traced.MenuClosed, cancel);
        await Input.KeysAsync(session, [.. Enumerable.Repeat(Input.Down, index + 1), Input.Return], cancel).ConfigureAwait(false);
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
        await Input.KeyAsync(session, Input.Escape, cancel).ConfigureAwait(false);
        return (await closed.ConfigureAwait(false)).About != Chosen;
    }

    /// <summary>Where the menu open is on the screen, in points from the main monitor's top left: the window at the menus' level.</summary>
    public static async Task<Area> BoundsAsync(OwnSession session, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "menus.js");
        await File.WriteAllTextAsync(script, Listed, cancel).ConfigureAwait(false);
        var told = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{Screen.PopUpMenuLevel}"], cancel: cancel).ConfigureAwait(false);
        var n = told.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Split(' ')
            .Select(each => (int)double.Parse(each, CultureInfo.InvariantCulture)).ToArray() ?? [];
        return n.Length == 4 ? new Area(n[0], n[1], n[2], n[3]) : throw new InvalidOperationException($"No menu is on the screen: {told.Error}");
    }
}
