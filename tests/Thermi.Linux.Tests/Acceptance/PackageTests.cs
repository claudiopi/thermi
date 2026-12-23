using System.Globalization;
using System.Text.Json.Nodes;
using Thermi.Linux.Agents;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// thermi's packages and their updates (<c>docs/specs/006-linux/spec.md</c>, R1, R25 and R26), in clean containers of each
/// distribution, from the packages one build packed, in <see cref="Built.Packages"/>.
/// </summary>
[Trait("Page", "None")]
public sealed partial class PackageTests
{
    // What each package puts on the PC, as spec.md lists it: the sensors' service, its units, rule and fans' polkit action, and thermi-cli on
    // every PATH; then the overlay, its window, its user unit, its launcher's entry, the GNOME extension, what starts it
    // at sign-in where the desktop brings no graphical session for systemd, and the Vulkan layer, amd64's and 32-bit x86's.
    private static readonly string[] SensorsFiles =
    [
        "/usr/bin/thermi-cli", "/usr/lib/thermi/thermi-sensors", "/usr/lib/systemd/system/thermi-sensors.service",
        "/usr/lib/systemd/system/thermi-sensors.socket", "/usr/lib/udev/rules.d/60-thermi-sensors.rules", "/usr/lib/sysusers.d/thermi-sensors.conf",
        "/usr/share/polkit-1/actions/io.github.claudiopi.thermi.fans.policy", "/usr/share/polkit-1/actions/io.github.claudiopi.thermi.updates.policy",
    ];

    private static readonly string[] ThermiFiles =
    [
        "/usr/bin/thermi", "/usr/lib/systemd/user/thermi.service", "/usr/share/applications/io.github.claudiopi.thermi.desktop", Metainfo,
        "/usr/share/gnome-shell/extensions/thermi@claudiopi.github.io/desktop.js",
        "/usr/share/gnome-shell/extensions/thermi@claudiopi.github.io/extension.js",
        "/usr/share/gnome-shell/extensions/thermi@claudiopi.github.io/metadata.json",
        "/usr/share/gnome-shell/extensions/thermi@claudiopi.github.io/pointerWatch.js",
        "/usr/share/gnome-shell/extensions/thermi@claudiopi.github.io/protocol.js",
        SignInEntry, SwaySignIn, "/usr/lib/thermi/libthermi_frames.so", "/usr/lib/thermi/libthermi_frames_32.so",
        "/usr/lib/thermi/thermi-frames.owner", "/usr/share/vulkan/implicit_layer.d/thermi_frames.json",
        "/usr/share/vulkan/implicit_layer.d/thermi_frames_32.json",
    ];

    private const string Metainfo = "/usr/share/metainfo/io.github.claudiopi.thermi.metainfo.xml";

    // The person's own: the link that starts the overlay at sign-in, and the extension the Shell installs for them.
    private const string StartsAtSignIn = "/home/person/.config/systemd/user/graphical-session.target.wants/thermi.service";
    // Beside the settings, that thermi's first start turned start at sign-in on, which it does once.
    private static readonly string TurnedOn = $"/home/person/.config/thermi/{Path.GetFileName(UserUnit.Marker)}";
    private const string Extension = "/home/person/.local/share/gnome-shell/extensions/thermi@claudiopi.github.io";

    private const string SignInEntry = "/etc/xdg/autostart/io.github.claudiopi.thermi-sign-in.desktop";
    private const string SwaySignIn = "/etc/sway/config.d/60-thermi.conf";

    // Holds a connection to the service, so it serves until the package stops it; it says so once served a line.
    private const string Holder = """
        import signal, socket
        client = socket.socket(socket.AF_UNIX)
        client.connect('/run/thermi/sensors.sock')
        client.makefile().readline()
        print('held', flush=True)
        signal.pause()
        """;

    // Serves the levers' channel over HTTP, as thermi's server does: apt fetches an index by its hash only from a server,
    // and reads a file: URI's in place. It says so once it listens.
    private static readonly string Server = $$"""
        import functools, http.server
        handler = functools.partial(http.server.SimpleHTTPRequestHandler, directory='{{Container.Work}}/channel')
        server = http.server.HTTPServer(('127.0.0.1', {{ChannelPort}}), handler)
        print('serving', flush=True)
        server.serve_forever()
        """;

    private const int ChannelPort = 8080;

    // The packages' budgets: installed, in MB, and each file to download, in bytes.
    private const int InstalledBudget = 34;

    private const long DownloadBudget = 12_000_000;

    // A system user with a graphical session of its own, as GDM's login screen runs one as gdm.
    private static readonly string Greeter = $"useradd -r -m -d /var/lib/greeter greeter && {Graphical("greeter", "/var/lib/greeter")}";

    // The person signed in to a desktop: logind's session of the class a person's has, through a PAM service of the test's
    // own, as an image may lack login's, and their graphical session. The session is open once its program runs, which says
    // so: systemd 255 never ends the start of a unit of PAM's that waits for it, as Type=exec does.
    private static readonly string SignsIn = $$"""
        printf 'auth required pam_permit.so\naccount required pam_permit.so\nsession required pam_systemd.so class=user\n' > /etc/pam.d/signs-in
        mkfifo -m 666 /run/signs-in
        systemd-run --quiet --uid=person -p PAMName=signs-in /bin/sh -c 'echo in > /run/signs-in; exec sleep infinity'
        timeout 30 head -n 1 /run/signs-in
        {{Graphical("person", "/home/person")}}
        """.ReplaceLineEndings("\n");

    // The service as it ends by itself 10 s after its last client: its process gone, the fans still to be given back, which
    // a drop-in of the test's puts off until the package manager takes the program away, or 10 s. It gives them back then,
    // and writes in the service's own folder what the program answered.
    private static readonly string Ending = """
        mkdir -p /run/systemd/system/thermi-sensors.service.d
        cat > /run/systemd/system/thermi-sensors.service.d/ending.conf <<'UNIT'
        [Service]
        ExecStopPost=
        ExecStopPost=/bin/sh -c 'for _ in $$(seq 200); do [ -e /usr/lib/thermi/thermi-sensors ] || break; sleep 0.05; done; \
            /usr/lib/thermi/thermi-sensors --give-back; echo $$? > /var/lib/thermi/given-back'
        UNIT
        systemctl daemon-reload && systemctl start thermi-sensors.service && systemctl kill --kill-whom=main thermi-sensors.service
        timeout 30 sh -c 'until [ "$(systemctl show -p SubState --value thermi-sensors.service)" = stop-post ]; do sleep 0.1; done' \
            || { echo 'thermi-sensors.service never reached stop-post' >&2; exit 1; }
        """.ReplaceLineEndings("\n");

    // The window's own unit for the overlay, LinuxFixes', and the person's user manager, kept running as at a sign-in.
    private const string Fallback = "thermi-overlay.service";

    private const string Lingers = "loginctl enable-linger person && systemctl start \"user@$(id -u person).service\"";

    // When the overlay last started in the person's session, 0 for never.
    private const string OverlayStarted = "systemctl --user --machine=person@ show -p ExecMainStartTimestampMonotonic --value thermi.service";

    // The user's own manager, kept running, with graphical-session.target active, which a unit of its own pulls in.
    // Its lines end as the shell reads them.
    private static string Graphical(string user, string home) => $$"""
        mkdir -p {{home}}/.config/systemd/user
        printf '[Unit]\nWants=graphical-session.target\n[Service]\nType=oneshot\nRemainAfterExit=yes\nExecStart=/bin/true\n' \
            > {{home}}/.config/systemd/user/desktop-session.service
        chown -R {{user}} {{home}} && loginctl enable-linger {{user}} && systemctl start "user@$(id -u {{user}}).service"
        systemctl --user --machine={{user}}@ daemon-reload && systemctl --user --machine={{user}}@ start desktop-session.service
        systemctl --user --machine={{user}}@ is-active graphical-session.target
        """.ReplaceLineEndings("\n");

    public enum Distribution
    {
        Ubuntu2404,
        Ubuntu2604,
        Debian13,
        Fedora,
        Arch,
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Distribution.Ubuntu2404)]
    [InlineData(Distribution.Ubuntu2604)]
    [InlineData(Distribution.Debian13)]
    [InlineData(Distribution.Fedora)]
    [InlineData(Distribution.Arch)]
    public async Task ThePackagesInstallWhatTheySay(Distribution row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var tool = Tool.Of(row);
        await using var pc = await Container.BootAsync(session, tool.Image, session.Home, cancel);
        // No network, so no mirror decides what installs.
        var reached = await pc.RunAsync("ls /sys/class/net", cancel);
        await pc.MustAsync(tool.Prepare(), cancel);
        // What reads the metainfo, from the distribution alone, before the package adds thermi's repository.
        await pc.MustAsync(Container.Installs(tool.Image, "appstream"), cancel);

        // thermi-cli reads the service, which its socket starts: what the package started, which its removal stops.
        await pc.MustAsync(tool.Install("thermi-sensors"), cancel);
        var cli = await pc.RunAsync("useradd -m person && su person -c 'thermi-cli status --schema 1'", cancel);
        await pc.MustAsync($"{tool.Sessions()} && {Greeter}", cancel);
        // The desktop's one file, which takes the place of a box's thermi-sensors, its service listening through the swap.
        await pc.MustAsync(tool.InstallDesktop(), cancel);
        var swapped = await pc.RunAsync("su person -c 'thermi-cli status --schema 1'", cancel);
        // The MCP server makes its tools as it starts, each parameter's JSON as the trimmed runtime has it, and ends with its stdin.
        var mcp = await pc.RunAsync("su person -c 'thermi-cli mcp < /dev/null'", cancel);
        // The overlay starts in a person's graphical session alone: a system user's never ran it.
        var greeter = await pc.RunAsync("systemctl --user --machine=greeter@ show -p ExecMainStartTimestampMonotonic --value thermi.service", cancel);
        // The overlay's surface on KDE Plasma, Hyprland and Sway, which thermi loads by name: what the package manager
        // installs by default with thermi, as the loader finds it, where the distribution has it. Ubuntu 24.04 has none.
        // Asked of the loader itself, which reads its cache and then the system's folders as dlopen does: the cache alone,
        // as ldconfig -p reads it, may not hold yet a library the package manager just put in those folders.
        var surface = await pc.RunAsync(row == Distribution.Ubuntu2404 ? "true" : "LD_PRELOAD=libgtk4-layer-shell.so.0 /usr/bin/env true", cancel);
        // What the runtime loads by name, which no file of the packages names, the packages declare all the same.
        await File.WriteAllTextAsync(Path.Combine(session.Home, "asked.awk"), Tool.Asked, cancel);
        var loaded = await pc.RunAsync(Tool.Load(), cancel);
        var unclaimed = await pc.MustAsync(tool.Unclaimed(), cancel);
        var files = (await pc.MustAsync(tool.Files(), cancel)).Split('\n');
        var signed = await pc.RunAsync(tool.SignedRepository(), cancel);
        var arm64 = await pc.RunAsync(tool.Arm64(), cancel);
        var profile = await pc.RunAsync(tool.AppArmor(), cancel);
        // Discover finds an installed app only through the package its metainfo names. grep reads all that appstreamcli
        // tells: one that left at the first match would end appstreamcli on a broken pipe, which pipefail counts.
        var metainfo = await pc.RunAsync(
            $"appstreamcli validate --pedantic --strict --no-net {Metainfo}"
                + $" && grep -Eq '<release version=\"[0-9][^\"@]*\" date=\"[0-9]{{4}}-[0-9]{{2}}-[0-9]{{2}}\"' {Metainfo}"
                + $" && appstreamcli get --details io.github.claudiopi.thermi | grep -x 'Package: {tool.Package("thermi")}'",
            cancel);
        // The overlay as the window starts it where no graphical session came, as on Xfce or Sway: a unit of its own, which
        // a removal stops as it does thermi.service, never left running on deleted files.
        await pc.MustAsync($"{Lingers} && systemd-run --user --machine=person@ --unit={Fallback} /usr/bin/sleep infinity", cancel);
        await pc.MustAsync(SignsIn, cancel);
        // What thermi makes in the person's home: start at sign-in turned on, with its mark, and the extension the Shell
        // installed from extensions.gnome.org; a reinstall, as an update or a downgrade, keeps them.
        await pc.MustAsync(
            $"systemctl --user --machine=person@ enable thermi.service && su person -c 'mkdir -p {Extension} ~/.config/thermi && touch {TurnedOn}'",
            cancel);
        // Reinstalled as the service ends by itself, whose socket the post-install starts again.
        await pc.MustAsync(Ending, cancel);
        await pc.MustAsync(tool.Reinstall(), cancel);
        // Nor does it start the overlay for the person signed in, who may have closed it.
        var closed = await pc.RunAsync(OverlayStarted, cancel);
        // What a person sees, which pacman, ignoring a failed install script, would not say.
        var relistens = await pc.RunAsync("systemctl is-active thermi-sensors.socket", cancel);
        var givenBack = await pc.RunAsync("cat /var/lib/thermi/given-back", cancel);
        await pc.MustAsync("rm -r /run/systemd/system/thermi-sensors.service.d && systemctl daemon-reload", cancel);
        // The Vulkan layer trusts the user that owns the file beside it, which the package gives to the service's on each
        // install, as a reinstall lays the file down as root's again.
        var trusted = await pc.RunAsync("stat -c %U /usr/lib/thermi/thermi-frames.owner", cancel);
        // What the packages put on the PC, both programs and the one runtime they share, in MB.
        var installed = await pc.MustAsync("du -sm /usr/lib/thermi | cut -f1", cancel);
        var made = await pc.RunAsync($"ls -d {StartsAtSignIn} {TurnedOn} {Extension}", cancel);
        // Installed again once what the package tool downloaded is gone, from the libraries on the PC alone.
        await pc.MustAsync(tool.Remove(), cancel);
        var left = await pc.RunAsync("systemctl is-active thermi-sensors.socket thermi-sensors.service || true; pgrep -x thermi-sensors || true", cancel);
        var fallback = await pc.RunAsync($"systemctl --user --machine=person@ is-active {Fallback}", cancel);
        var signIn = await pc.RunAsync($"ls {SignInEntry} {SwaySignIn}", cancel);
        var unmade = await pc.RunAsync($"ls -d {StartsAtSignIn} {TurnedOn} {Extension} 2>/dev/null || true", cancel);
        await pc.ForgetDownloadsAsync(cancel);
        await pc.MustAsync(tool.InstallDesktop(offline: true), cancel);
        // The overlay starts at once for the person signed in, as on a first install: the start that turns start at sign-in on.
        var shown = await pc.RunAsync(OverlayStarted, cancel);
        // Installed again after a removal, which left apt its files' record, the socket listens as on a first install.
        var listens = await pc.RunAsync("systemctl is-active thermi-sensors.socket", cancel);
        // The settings, and the first start's mark with no link beside it: start at sign-in as the person turned it off.
        // Stopped before, as its first start may turn it on still.
        await pc.MustAsync("systemctl --user --machine=person@ stop thermi.service && systemctl --user --machine=person@ disable thermi.service", cancel);
        await pc.MustAsync($"su person -c 'mkdir -p ~/.config/thermi && echo {{}} > ~/.config/thermi/config.json && touch {TurnedOn}'", cancel);
        // The next update is one again, which starts nothing.
        var exited = await pc.RunAsync(OverlayStarted, cancel);
        await pc.MustAsync(tool.Reinstall(), cancel);
        var updated = await pc.RunAsync(OverlayStarted, cancel);
        await pc.MustAsync(tool.Purge(), cancel);
        var kept = await pc.RunAsync($"cat /home/person/.config/thermi/config.json && ls {TurnedOn}", cancel);
        var linked = await pc.RunAsync("ls /etc/systemd/system/sockets.target.wants/thermi-sensors.socket", cancel);

        Assert.Equal("lo", reached.Out.Trim());
        Assert.Equal(0, cli.Exit);
        // Installed by a package, thermi updates with the system, on the stable channel the package added.
        var about = JsonNode.Parse(cli.Out)!;
        Assert.Equal(("stable", "system"), ((string?)about["channel"], (string?)about["updates"]));
        Assert.True(swapped.Exit == 0, $"thermi-cli once thermi took thermi-sensors' place: {swapped.Out}{swapped.Error}");
        Assert.True(mcp.Exit == 0 && mcp.Error.Length == 0, $"thermi-cli mcp: {mcp.Error}");
        Assert.Equal("0", greeter.Out.Trim());
        // The loader tells a library it cannot preload on stderr, and runs the program all the same.
        Assert.True(surface.Exit == 0 && surface.Error.Length == 0, $"gtk4-layer-shell did not install with thermi: {surface.Error}");
        Assert.True(loaded.Exit == 0, $"thermi-cli, over a settings file: {loaded.Out}{loaded.Error}");
        Assert.Empty(unclaimed.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        // Each file spec.md lists is among the package's; the rest, the libraries it holds and the docs a distribution
        // asks of every package, may be there too.
        Assert.Empty(SensorsFiles.Concat(ThermiFiles).Except(files, StringComparer.Ordinal));
        Assert.Equal("active", relistens.Out.Trim());
        // The fans are given back whenever the service ends, the package's own files being replaced meanwhile.
        Assert.Equal("0", givenBack.Out.Trim());
        Assert.Equal("thermi", trusted.Out.Trim());
        // A package that brings back the runtime the trim left out (docs/adr/0048-the-linux-packages-carry-only-the-runtime-thermi-uses.md) shows here.
        Assert.InRange(int.Parse(installed.Trim(), CultureInfo.InvariantCulture), 1, InstalledBudget);
        Assert.All(
            Directory.GetFiles(Built.Packages).Where(file => Path.GetExtension(file) is ".deb" or ".rpm"),
            package => Assert.InRange(new FileInfo(package).Length, 1, DownloadBudget));
        // Nothing the packages started runs after their removal: neither unit, nor any process of the service's.
        Assert.Equal(["inactive", "inactive"], left.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal("inactive", fallback.Out.Trim());
        // Nor does anything start it at the next sign-in: what would, in /etc, is no conffile, which a removal would keep.
        Assert.Equal("", signIn.Out.Trim());
        // Nor does what the person's home held for thermi stay behind it, which the reinstall kept.
        Assert.True(made.Exit == 0, $"A reinstall took away what thermi made in the home: {made.Error}");
        Assert.Equal("", unmade.Out.Trim());
        Assert.Equal("active", listens.Out.Trim());
        Assert.Equal("0", closed.Out.Trim());
        Assert.NotEqual(0, long.Parse(shown.Out.Trim(), CultureInfo.InvariantCulture));
        // systemd forgets a unit that ended and nothing names, so when it last started may be gone.
        Assert.Contains(updated.Out.Trim(), new[] { "0", exited.Out.Trim() });
        Assert.True(signed.Exit == 0, $"No signed repository of thermi's: {signed.Error}");
        Assert.True(arm64.Exit == 0, $"No arm64 package of the same version: {arm64.Error}");
        Assert.True(profile.Exit == 0, $"thermi's AppArmor profile: {profile.Out}{profile.Error}");
        Assert.True(metainfo.Exit == 0, $"thermi's AppStream metainfo: {metainfo.Out}{metainfo.Error}");
        // A purge, or a removal where the package manager has none, leaves each person's settings, their own turning start
        // at sign-in off too, and no socket to listen.
        Assert.Equal($"{{}}\n{TurnedOn}", kept.Out.Trim());
        Assert.NotEqual(0, linked.Exit);
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Distribution.Ubuntu2604)]
    [InlineData(Distribution.Fedora)]
    public async Task UpdatesComeFromThermisRepository(Distribution row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var tool = Tool.Of(row);
        var channel = Path.Combine(session.Home, "channel");
        await File.WriteAllTextAsync(Path.Combine(session.Home, "hold.py"), Holder, cancel);
        await using var pc = await Container.BootAsync(session, tool.Image, session.Home, cancel);
        var levers = new Levers(session, channel);
        // The build and a newer one, each published as the release workflow publishes a version from the packages it packed:
        // the build as a release is, to both channels, and the newer one as a merge is, to beta, then promoted.
        var (first, next) = (Built.PackedVersion(Built.Packages), Built.PackedVersion(Built.Newer));
        var earlier = await levers.PackedEarlierAsync(cancel);
        await levers.RunAsync(["publish", first, "--channel", "stable"], cancel, earlier);
        await levers.RunAsync(["publish", first, "--channel", "beta"], cancel, earlier);
        levers.Snapshot();
        // The first version from the channel's own files, which adds the repository, then pointed at the channel the test serves.
        // What the test runs is installed before, as an install once the repository is added answers yes to its key for dnf.
        await pc.MustAsync(
            $"{tool.Prepare()} && {Container.Installs(tool.Image, $"{tool.Python} {tool.Stores} {tool.Unattended}")}"
                + $" && {tool.InstallFromChannel("thermi-sensors", first)} && {tool.Served()}",
            cancel);
        const string Serving = "systemctl show -p MainPID --value thermi-sensors.service";
        await ServeAsync(pc, session.Home, cancel);
        await pc.MustAsync(InBackground("hold.py", "/tmp/held"), cancel);
        var before = (await pc.MustAsync(Serving, cancel)).Trim();

        await levers.RunAsync(["publish", next, "--channel", "beta"], cancel, Built.Newer);
        levers.Unfetched(next);
        await levers.RunAsync(["promote", "--from", "beta", "--to", "stable"], cancel);
        // Updated unattended, as by dnf-automatic, with no one to confirm the repository's key, the PC takes the update.
        var looked = await pc.RunAsync(tool.UpdateUnattended(next), cancel);
        var updated = await pc.MustAsync(tool.Update(), cancel);
        var newer = (await pc.MustAsync(tool.Version("thermi-sensors"), cancel)).Trim();
        var catalog = await pc.RunAsync(tool.Catalog(), cancel);
        // The old service is gone, though a client held it, and the one the next client starts, served once, is the new version's.
        var serving = (await pc.MustAsync($"[ ! -e /proc/{before} ] && {InBackground("hold.py", "/tmp/held-again")} && {Serving}", cancel)).Trim();
        var serves = await pc.MustAsync($"/proc/{serving}/exe --version", cancel);
        // Rolled back on beta, then promoted, as a bad version found on beta first leaves stable too: stable offers beta's
        // packages of the version before, under the number they were packed again with.
        await levers.RunAsync(["rollback", "--channel", "beta"], cancel);
        await levers.RunAsync(["promote", "--from", "beta", "--to", "stable"], cancel);
        var rolledBack = await UpdatedAsync(pc, tool, cancel);
        // The offer before beta's rollback is of a package below the one PCs took, which none would install again.
        var offered = levers.Served("beta");
        var refused = await levers.PullAsync(["restore", "--before-last", "--channel", "beta"], cancel);
        var kept = levers.Served("beta");
        // The version before, published under a higher number, so every PC takes it.
        var runs = await pc.MustAsync("/usr/lib/thermi/thermi-sensors --version", cancel);
        await levers.RunAsync(["disable", "--channel", "stable"], cancel);
        var disabled = await UpdatedAsync(pc, tool, cancel);
        // Refused, a repository leaves the version the PC holds, and the system's updater says why; whether it ends with 0
        // differs by tool.
        await levers.ServeForeignAsync(cancel);
        var foreign = await pc.RunAsync(tool.Update(), cancel);
        var keptFromForeign = (await pc.MustAsync(tool.Version("thermi-sensors"), cancel)).Trim();
        // The offer before the last, offered again: apt holds it as its newest Release, which it would not be if signed then.
        await levers.RunAsync(["restore", "--before-last", "--channel", "stable"], cancel);
        var restored = await UpdatedAsync(pc, tool, cancel);
        var heldRestored = tool.HeldRelease is { } read ? (await pc.MustAsync(read, cancel)).Trim() : null;
        // A mirror's copy of the channel as it first was, of a version older than the PC's: it never takes the PC back.
        var restoredDate = levers.ServedDate();
        levers.ServeSnapshot();
        await pc.RunAsync(tool.Update(), cancel);
        var keptFromOlder = (await pc.MustAsync(tool.Version("thermi-sensors"), cancel)).Trim();
        var heldOlder = tool.HeldRelease is { } again ? (await pc.MustAsync(again, cancel)).Trim() : null;

        Assert.True(looked.Exit == 0, $"An unattended update: {looked.Out}{looked.Error}");
        Assert.StartsWith(next, newer, StringComparison.Ordinal);
        // apt found each of thermi's indexes by the hash the Release names, so a PC that read the offer before finds its own
        // still: it fell back from none. dnf has no such fallback to say.
        Assert.DoesNotMatch($@"(?m)^Ign:.*127\.0\.0\.1:{ChannelPort}", updated);
        Assert.True(catalog.Exit == 0, $"The stores' catalog of thermi's repository: {catalog.Out}{catalog.Error}");
        Assert.NotEqual(before, serving);
        Assert.StartsWith(next, serves.Trim(), StringComparison.Ordinal);
        Assert.NotEqual(newer, rolledBack);
        Assert.StartsWith(first, runs.Trim(), StringComparison.Ordinal);
        Assert.NotEqual(0, refused.Exit);
        Assert.Equal(offered, kept);
        Assert.Equal(rolledBack, disabled);
        Assert.Equal(rolledBack, keptFromForeign);
        Assert.Matches(tool.Unsigned, foreign.Out + foreign.Error);
        Assert.Equal(rolledBack, restored);
        Assert.Equal(rolledBack, keptFromOlder);
        // apt keeps the newest Release it read; dnf, which has no such check, reads the older index but installs nothing older.
        Assert.Equal(tool.HeldRelease is null ? null : restoredDate, heldRestored);
        Assert.Equal(heldRestored, heldOlder);
    }

    /// <summary>The levers' channel in the test's folder, served in <paramref name="pc"/> where <see cref="Tool.Served"/> points the repository.</summary>
    internal static async Task ServeAsync(Container pc, string home, CancellationToken cancel)
    {
        await File.WriteAllTextAsync(Path.Combine(home, "serve.py"), Server, cancel);
        await pc.MustAsync(InBackground("serve.py", "/tmp/served"), cancel);
    }

    // A script of the test's folder run in the background once it says it is ready, its output to a pipe the shell reads
    // once, so the shell ends.
    private static string InBackground(string script, string pipe) =>
        $"mkfifo {pipe} && (python3 {Container.Work}/{script} > {pipe} 2>/dev/null < /dev/null &) && read -r _ < {pipe}";

    // The version the system's updater installed, after it looked for updates.
    private static async Task<string> UpdatedAsync(Container pc, Tool tool, CancellationToken cancel)
    {
        await pc.MustAsync(tool.Update(), cancel);
        return (await pc.MustAsync(tool.Version("thermi-sensors"), cancel)).Trim();
    }
}
