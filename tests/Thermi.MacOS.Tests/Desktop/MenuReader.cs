using System.Globalization;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// A menu thermi has open, as VoiceOver reads it, through the accessibility of System Events, which the user of a session
/// made for tests lets osascript use: AppKit's own menus are the only ones it finds there, with their titles.
/// </summary>
internal static class MenuReader
{
    // Lists the titles of the menu the app of a pid has open, its overlay's or one of its menu bar items', "-" for a
    // separator; clicks the entry at an index. A menu opens as the app takes the click, which tells no one, so it is looked
    // for every tenth of a second, as many times as given. A menu found nowhere says what the accessibility lists of the app
    // instead, for the test that waited for it to say.
    private const string Read = """
        function run([pid, looks, choose]) {
          const app = Application('System Events').processes.whose({ unixId: Number(pid) })[0];
          const open = () => {
            if (app.menus.length > 0) { return app.menus[0]; }
            const popped = app.uiElements.whose({ role: 'AXMenu' });
            if (popped.length > 0) { return popped[0]; }
            const items = app.menuBars.length > 1 ? app.menuBars[1].menuBarItems() : [];
            const status = items.find(each => each.menus.length > 0);
            return status === undefined ? null : status.menus[0];
          };
          const began = Date.now();
          let menu = open();
          let look = 1;
          for (; menu === null && look < Number(looks); look++) { delay(0.1); menu = open(); }
          if (menu === null) {
            const roles = app.uiElements().map(each => { try { return each.role(); } catch (e) { return '?'; } });
            return `none: ${look} looks in ${Date.now() - began} ms, in front ${app.frontmost()}, elements ${roles.join(',')}`;
          }
          if (choose === 'bounds') { return [...menu.position(), ...menu.size()].join(' '); }
          const items = menu.menuItems();
          if (choose !== undefined) { items[Number(choose)].click(); return ''; }
          return items.map(item => item.title() || '-').join('\n');
        }
        """;

    // A line's bound, in looks a tenth of a second apart.
    private static readonly string Looks = $"{Bound.LineSeconds}0";

    // What the script says where it found no menu.
    private const string None = "none:";

    /// <summary>
    /// The titles of the entries of the menu <paramref name="pid"/> has open, separators left out; none when it has none, or,
    /// where it is <paramref name="opening"/>, once it opened.
    /// </summary>
    public static async Task<IReadOnlyList<string>> EntriesAsync(OwnSession session, int pid, CancellationToken cancel, bool opening = false)
    {
        var told = await RunAsync(session, [$"{pid}", opening ? Looks : "1"], cancel).ConfigureAwait(false);
        return told.StartsWith(None, StringComparison.Ordinal) ? [] : [.. told.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(title => title != "-")];
    }

    /// <summary>Chooses the entry at <paramref name="index"/> of the menu <paramref name="pid"/> has open, separators counted out.</summary>
    public static async Task ChooseAsync(OwnSession session, int pid, int index, CancellationToken cancel)
    {
        var told = await RunAsync(session, [$"{pid}", Looks], cancel).ConfigureAwait(false);
        var entries = told.StartsWith(None, StringComparison.Ordinal)
            ? []
            : told.Split('\n').Select((title, each) => (title, each)).Where(entry => entry.title is not ("-" or "")).ToList();
        var at = index >= 0 && index < entries.Count
            ? entries[index].each
            : throw new InvalidOperationException($"System Events read no entry {index} of thermi's menu: {told}");
        await RunAsync(session, [$"{pid}", "1", $"{at}"], cancel).ConfigureAwait(false);
    }

    /// <summary>Where the menu <paramref name="pid"/> has open is on the screen, in points from the main monitor's top left.</summary>
    public static async Task<Area> BoundsAsync(OwnSession session, int pid, CancellationToken cancel)
    {
        var told = await RunAsync(session, [$"{pid}", Looks, "bounds"], cancel).ConfigureAwait(false);
        var n = told.StartsWith(None, StringComparison.Ordinal)
            ? []
            : told.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(each => (int)double.Parse(each, CultureInfo.InvariantCulture)).ToArray();
        return n.Length == 4 ? new Area(n[0], n[1], n[2], n[3]) : throw new InvalidOperationException($"System Events placed no menu: {told}");
    }

    private static async Task<string> RunAsync(OwnSession session, string[] args, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "menu.js");
        await File.WriteAllTextAsync(script, Read, cancel).ConfigureAwait(false);
        var ran = await session.RunAsync("osascript", ["-l", "JavaScript", script, .. args], cancel: cancel).ConfigureAwait(false);
        return ran.Exit == 0 ? ran.Out : throw new InvalidOperationException($"System Events read no menu: {ran.Error}");
    }
}
