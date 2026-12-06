using System.Globalization;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The settings window's page as VoiceOver reads it, through the accessibility of System Events: WebKit gives the page's
/// buttons to it by the names a person hears, which a test presses as a person does.
/// </summary>
internal static class WindowPage
{
    // Presses the first button of the app of a pid's front window, page included, whose name is the one given, looked at
    // again every tenth of a second while what it reads goes as it reads it (-1728): a live page, as the busiest processes',
    // draws its elements again each second.
    private const string Press = """
        function run([pid, name, tries]) {
          const app = Application('System Events').processes.whose({ unixId: Number(pid) })[0];
          for (let left = Number(tries); left > 0; left--) {
            try {
              const button = app.windows[0].entireContents().find(each => each.role() === 'AXButton' && each.name() === name);
              if (button === undefined) { throw new Error('No button ' + name); }
              button.actions.byName('AXPress').perform();
              return;
            } catch (gone) {
              if (gone.errorNumber !== -1728) { throw gone; }
            }
            delay(0.1);
          }
          throw new Error('The page never held still enough to press ' + name);
        }
        """;

    // The middle of the first button of the app of a pid's front window whose name starts with the one given, in the screen's
    // points, looked at every tenth of a second until the page shows it, as a click of the page's draws it a moment later;
    // and again while what it reads goes as it reads it (-1728), as a window just opened reaches System Events a moment
    // after it is key, and a live page draws its elements again each second.
    private const string Find = """
        function run([pid, name, tries]) {
          const app = Application('System Events').processes.whose({ unixId: Number(pid) })[0];
          for (let left = Number(tries); left > 0; left--) {
            try {
              const button = app.windows[0].entireContents().find(each => each.role() === 'AXButton' && String(each.name()).startsWith(name));
              if (button !== undefined) {
                const [[x, y], [width, height]] = [button.position(), button.size()];
                return `${Math.round(x + width / 2)} ${Math.round(y + height / 2)}`;
              }
            } catch (gone) {
              if (gone.errorNumber !== -1728) { throw gone; }
            }
            delay(0.1);
          }
          throw new Error('No button ' + name);
        }
        """;

    /// <summary>
    /// Where the button whose name starts with <paramref name="name"/> shows in the window of <paramref name="pid"/>, for a
    /// person's click, which also takes the focus, as pressing it through the accessibility does not.
    /// </summary>
    public static async Task<(int X, int Y)> CenterAsync(OwnSession session, int pid, string name, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "find.js");
        await File.WriteAllTextAsync(script, Find, cancel).ConfigureAwait(false);
        var found = await session.RunAsync("osascript", ["-l", "JavaScript", script, $"{pid}", name, $"{Bound.LineSeconds}0"], cancel: cancel)
            .ConfigureAwait(false);
        var at = found.Out.Trim().Split(' ');
        return found.Exit == 0 && at.Length == 2
            ? (int.Parse(at[0], CultureInfo.InvariantCulture), int.Parse(at[1], CultureInfo.InvariantCulture))
            : throw new InvalidOperationException($"The page shows no button {name}: {found.Error}");
    }

    /// <summary>Presses the button named <paramref name="name"/> in the window of <paramref name="pid"/>.</summary>
    public static async Task PressAsync(OwnSession session, int pid, string name, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "press.js");
        await File.WriteAllTextAsync(script, Press, cancel).ConfigureAwait(false);
        string[] args = ["-l", "JavaScript", script, $"{pid}", name, $"{Bound.LineSeconds}0"];
        var pressed = await session.RunAsync("osascript", args, cancel: cancel).ConfigureAwait(false);
        if (pressed.Exit != 0)
        {
            throw new InvalidOperationException($"The page has no button to press: {pressed.Error}");
        }
    }
}
