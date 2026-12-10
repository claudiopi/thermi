using System.Globalization;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The settings window's page as VoiceOver reads it, through the accessibility of System Events: WebKit gives the page's
/// buttons to it by the names a person hears, which a test presses as a person does.
/// </summary>
internal static class WindowPage
{
    // Presses the first button, or control of the role given, of the app of a pid's front window, page included, whose name
    // is the one given, or starts with it where the button's name holds more, as an expander's holds its hint.
    private const string Press = """
        function run([pid, name, starts, role]) {
          const app = Application('System Events').processes.whose({ unixId: Number(pid) })[0];
          const named = each => starts === 'starts' ? String(each.name()).startsWith(name) : each.name() === name;
          const button = app.windows[0].entireContents().find(each => each.role() === role && named(each));
          if (button === undefined) { throw new Error('No button ' + name); }
          button.actions.byName('AXPress').perform();
        }
        """;

    // The middle of the first button of the app of a pid's front window whose name starts with the one given, or of a text
    // that does, in the screen's points, looked at every tenth of a second until the page shows it, as a click of the
    // page's draws it a moment later, and until System Events knows the process and its window, a moment after the window
    // is key, or after the process starts.
    private const string Find = """
        function run([pid, name, tries, role]) {
          const apps = Application('System Events').processes.whose({ unixId: Number(pid) });
          const named = each => String(role === 'AXStaticText' ? each.value() : each.name()).startsWith(name);
          for (let left = Number(tries); left > 0; left--) {
            const known = apps.length > 0 && apps[0].windows.length > 0;
            const button = known ? apps[0].windows[0].entireContents().find(each => each.role() === role && named(each)) : undefined;
            if (button !== undefined) {
              const [[x, y], [width, height]] = [button.position(), button.size()];
              return `${Math.round(x + width / 2)} ${Math.round(y + height / 2)}`;
            }
            delay(0.1);
          }
          throw new Error('No button ' + name);
        }
        """;

    // Whether the app of a pid's front window shows a text that is the one given, looked at every tenth of a second until it
    // does, as the page draws what the app answered a moment after, for as many seconds as given: one look at a whole page
    // takes seconds of its own, so a count of looks would far outlast them. A look meets what the page took away while it
    // read, as a dialog closing, which System Events can no longer get: that look found nothing, and the next one reads again.
    private const string Shows = """
        function run([pid, text, seconds]) {
          const app = Application('System Events').processes.whose({ unixId: Number(pid) })[0];
          const shown = () => {
            try { return app.windows[0].entireContents().some(each => each.role() === 'AXStaticText' && each.value() === text); }
            catch (gone) { return false; }
          };
          for (const end = Date.now() + 1000 * Number(seconds); Date.now() < end;) {
            if (shown()) { return 'shown'; }
            delay(0.1);
          }
          return 'not shown';
        }
        """;

    /// <summary>
    /// Whether the window of <paramref name="pid"/> shows <paramref name="text"/> as a person reads it, within the bound of
    /// a line.
    /// </summary>
    public static async Task<bool> ShowsAsync(OwnSession session, int pid, string text, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "shows.js");
        await File.WriteAllTextAsync(script, Shows, cancel).ConfigureAwait(false);
        var found = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{pid}", text, Bound.LineSeconds], cancel: cancel)
            .ConfigureAwait(false);
        return found.Exit == 0 ? found.Out.Trim() == "shown" : throw new InvalidOperationException($"The page could not be read: {found.Error}");
    }

    /// <summary>
    /// Where the button whose name starts with <paramref name="name"/> shows in the window of <paramref name="pid"/>, for a
    /// person's click, which also takes the focus, as pressing it through the accessibility does not.
    /// </summary>
    public static async Task<(int X, int Y)> CenterAsync(
        OwnSession session, int pid, string name, CancellationToken cancel, string role = "AXButton")
    {
        var script = Path.Combine(session.Temporary, "find.js");
        await File.WriteAllTextAsync(script, Find, cancel).ConfigureAwait(false);
        string[] args = ["-l", "JavaScript", script, $"{pid}", name, $"{Bound.LineSeconds}0", role];
        var found = await session.RunAsync("osascript", args, cancel: cancel).ConfigureAwait(false);
        var at = found.Out.Trim().Split(' ');
        return found.Exit == 0 && at.Length == 2
            ? (int.Parse(at[0], CultureInfo.InvariantCulture), int.Parse(at[1], CultureInfo.InvariantCulture))
            : throw new InvalidOperationException($"The page shows no button {name}: {found.Error}");
    }

    /// <summary>
    /// Presses the button, or the control of <paramref name="role"/>, named <paramref name="name"/> in the window of
    /// <paramref name="pid"/>.
    /// </summary>
    public static async Task PressAsync(
        OwnSession session, int pid, string name, CancellationToken cancel, bool starts = false, string role = "AXButton")
    {
        var script = Path.Combine(session.Temporary, "press.js");
        await File.WriteAllTextAsync(script, Press, cancel).ConfigureAwait(false);
        string[] args = ["-l", "JavaScript", script, $"{pid}", name, starts ? "starts" : "is", role];
        var pressed = await session.RunAsync("osascript", args, cancel: cancel).ConfigureAwait(false);
        if (pressed.Exit != 0)
        {
            throw new InvalidOperationException($"The page has no button to press: {pressed.Error}");
        }
    }
}
