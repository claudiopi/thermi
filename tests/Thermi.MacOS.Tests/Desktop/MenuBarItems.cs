using System.Globalization;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// thermi's items in the menu bar, as the window server lists them: macOS 26 draws every app's in windows of Control
/// Center's, each named as the app names its item, <c>thermi</c> and <c>item:</c> with the item's id, where an earlier
/// macOS lists them as the app's own. A test captures them and clicks them there, as a person does.
/// </summary>
internal static class MenuBarItems
{
    // The most of thermi's seconds a test waits for its items to show in the menu bar.
    private const int Seconds = 5;

    // Lists, right to left, the windows of thermi's items at the menu bar's level of 25, the first made the rightmost, so
    // thermi's icon first; or with "all", every window of the menu bar with its owner and name, for a failure to say what
    // it holds.
    private const string Listed = """
        ObjC.import('CoreGraphics');
        function run([pid, all]) {
          const bar = ObjC.deepUnwrap(ObjC.castRefToObject($.CGWindowListCopyWindowInfo(1, 0))).filter(window => window.kCGWindowLayer === 25);
          const name = window => window.kCGWindowName ?? '';
          const thermis = bar.filter(window => window.kCGWindowOwnerPID === Number(pid)
            || (window.kCGWindowOwnerName === 'Control Center' && (name(window) === 'thermi' || name(window).startsWith('item:'))));
          const area = ({ kCGWindowBounds: b }) => [b.X, b.Y, b.Width, b.Height].join(' ');
          return all ? bar.map(window => `${window.kCGWindowOwnerName} "${name(window)}" ${area(window)}`).join('\n')
            : thermis.sort((one, other) => other.kCGWindowBounds.X - one.kCGWindowBounds.X).map(area).join('\n');
        }
        """;

    /// <summary>
    /// Each of thermi's items' area, in points from the main monitor's top left, thermi's icon first, once <paramref name="least"/>
    /// show and stay where they were a second of thermi's before: the menu bar takes an item in at a smaller size first.
    /// </summary>
    public static async Task<IReadOnlyList<(int X, int Y, int Width, int Height)>> AreasAsync(
        OwnSession session, SessionProcess thermi, CancellationToken cancel, int least = 1)
    {
        var script = Path.Combine(session.Temporary, "menubar.js");
        await File.WriteAllTextAsync(script, Listed, cancel).ConfigureAwait(false);
        List<(int X, int Y, int Width, int Height)> before = [];
        for (var second = 0; second < Seconds; second++)
        {
            var told = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{thermi.Id}"], cancel: cancel).ConfigureAwait(false);
            List<(int X, int Y, int Width, int Height)> areas =
            [
                .. told.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Split(' ').Select(each => (int)double.Parse(each, CultureInfo.InvariantCulture)).ToArray())
                    .Select(n => (n[0], n[1], n[2], n[3])),
            ];
            if (areas.Count >= least && areas.SequenceEqual(before))
            {
                return areas;
            }

            before = areas;
            await Traced.NextAsync(thermi.Error, Traced.Paint, cancel).ConfigureAwait(false);
        }

        var listed = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{thermi.Id}", "all"], cancel: cancel).ConfigureAwait(false);
        throw new InvalidOperationException($"thermi's items are not in the menu bar, which holds:\n{listed.Out}{listed.Error}");
    }

    /// <summary>Clicks the item at <paramref name="item"/>, thermi's icon first, as a person does.</summary>
    public static async Task ClickAsync(OwnSession session, SessionProcess thermi, CancellationToken cancel, int item = 0)
    {
        var (x, y, width, height) = (await AreasAsync(session, thermi, cancel, item + 1).ConfigureAwait(false))[item];
        await Input.ClickAsync(session, x + (width / 2), y + (height / 2), cancel).ConfigureAwait(false);
    }
}
