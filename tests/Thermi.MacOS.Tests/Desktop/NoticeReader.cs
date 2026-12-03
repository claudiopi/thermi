namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The notifications on the Mac's screen, as VoiceOver reads them, through the accessibility of System Events: each of
/// Notification Center's banners, with the app it says it is from, its title and its buttons, which a test clicks as a
/// person clicks the banner itself.
/// </summary>
internal static class NoticeReader
{
    // Notification Center's banners, each a group of texts and buttons at any depth of its windows, as macOS nests them in
    // groups and scroll areas; none while it runs no process, as before its first notification.
    private const string Banners = """
        function banners() {
          const events = Application('System Events');
          if (!events.processes.name().includes('NotificationCenter')) {
            return [];
          }
          const found = [];
          const walk = (element, depth) => {
            for (const kind of ['groups', 'scrollAreas']) {
              let children = [];
              try { children = element[kind](); } catch (e) { }
              for (const child of children) {
                let texts = [];
                let buttons = [];
                try { texts = child.staticTexts.value(); buttons = child.buttons.name(); } catch (e) { }
                if (texts.length >= 2) {
                  found.push({ banner: child, texts, buttons });
                }
                if (depth < 8) {
                  walk(child, depth + 1);
                }
              }
            }
          };
          events.processes.byName('NotificationCenter').windows().forEach(window => walk(window, 0));
          return found;
        }

        """;

    // Lists each banner as "app|title|button,button", or clicks the banner of a title itself.
    private const string Read = Banners + """
        function run([title]) {
          const said = banners();
          if (title !== undefined) {
            said.find(notice => notice.texts[1] === title).banner.actions.byName('AXPress').perform();
            return '';
          }
          return said.map(notice => [notice.texts[0], notice.texts[1], notice.buttons.join(',')].join('|')).join('\n');
        }
        """;

    // Everything Notification Center's windows hold, a line each, for a person to see how macOS drew a banner.
    private const string Tree = """
        function run() {
          const events = Application('System Events');
          if (!events.processes.name().includes('NotificationCenter')) {
            return 'no NotificationCenter process';
          }
          const said = (item, what) => { try { return String(item[what]()); } catch (e) { return ''; } };
          return events.processes.byName('NotificationCenter').windows().flatMap(window => [window, ...window.entireContents()])
            .map(item => ['role', 'description', 'name', 'value'].map(what => said(item, what)).join(' | ')).join('\n');
        }
        """;

    // macOS asks once whether an app may show notifications, in a banner of its own: Allow, as a button or in its Options,
    // as thermi tells its first notice; none comes once the user of the test Mac allowed thermi.
    private const string Allow = Banners + """
        function run() {
          for (let tries = 0; tries < 20; tries++) {
            for (const { banner, buttons } of banners()) {
              if (buttons.includes('Allow')) {
                banner.buttons.byName('Allow').click();
                return 'allowed';
              }
              let options = [];
              try { options = banner.menuButtons.name(); } catch (e) { }
              if (options.includes('Options')) {
                banner.menuButtons.byName('Options').click();
                delay(0.5);
                banner.menuButtons.byName('Options').menus[0].menuItems.byName('Allow').click();
                return 'allowed';
              }
            }
            delay(0.25);
          }
          return '';
        }
        """;

    /// <summary>Why a test of notifications skips on a Mac that shows none, as the CI's runner, which refuses them unasked.</summary>
    public const string NoCenter = "This Mac shows no notifications: Notification Center does not run, as on the CI's runner.";

    /// <summary>Whether this Mac shows notifications at all: Notification Center runs in a person's session.</summary>
    public static async Task<bool> CenterRunsAsync(OwnSession session, CancellationToken cancel) =>
        (await session.RunAsync("pgrep", ["-x", "NotificationCenter"], cancel: cancel).ConfigureAwait(false)).Exit == 0;

    /// <summary>Allows thermi's notifications where macOS asks for it, as the person does the first time.</summary>
    public static async Task AllowAsync(OwnSession session, CancellationToken cancel)
    {
        await KeepTreeAsync(session, cancel).ConfigureAwait(false);
        var ran = await RunAsync(session, "allow.js", Allow, [], cancel).ConfigureAwait(false);
        if (ran.Exit != 0)
        {
            throw new InvalidOperationException($"System Events could not allow thermi's notifications: {ran.Error}");
        }
    }

    /// <summary>The notifications on screen now, from any app.</summary>
    public static async Task<IReadOnlyList<(string App, string Title, string[] Buttons)>> ShownAsync(OwnSession session, CancellationToken cancel)
    {
        await KeepTreeAsync(session, cancel).ConfigureAwait(false);
        var told = await ReadAsync(session, [], cancel).ConfigureAwait(false);
        return
        [
            .. told.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split('|'))
                .Select(n => (n[0], n[1], n[2].Split(',', StringSplitOptions.RemoveEmptyEntries))),
        ];
    }

    /// <summary>Clicks the notification titled <paramref name="title"/> itself, as a person does who clicks it and no button.</summary>
    public static Task PressAsync(OwnSession session, string title, CancellationToken cancel) => ReadAsync(session, [title], cancel);

    private static async Task<string> ReadAsync(OwnSession session, string[] args, CancellationToken cancel)
    {
        var ran = await RunAsync(session, "notices.js", Read, args, cancel).ConfigureAwait(false);
        return ran.Exit == 0 ? ran.Out : throw new InvalidOperationException($"System Events read no notification: {ran.Error}");
    }

    // What Notification Center showed, kept beside the screens where the CI keeps them.
    private static async Task KeepTreeAsync(OwnSession session, CancellationToken cancel)
    {
        if (Environment.GetEnvironmentVariable(Screen.Kept) is not { Length: > 0 })
        {
            return;
        }

        var tree = Path.Combine(session.Temporary, "notices.txt");
        var ran = await RunAsync(session, "tree.js", Tree, [], cancel).ConfigureAwait(false);
        await File.WriteAllTextAsync(tree, ran.Out + ran.Error, cancel).ConfigureAwait(false);
        Screen.Keep(tree, "notices", ".txt");
    }

    private static async Task<Ran> RunAsync(OwnSession session, string name, string code, string[] args, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, name);
        await File.WriteAllTextAsync(script, code, cancel).ConfigureAwait(false);
        return await session.RunAsync("osascript", ["-l", "JavaScript", script, .. args], cancel: cancel).ConfigureAwait(false);
    }
}
