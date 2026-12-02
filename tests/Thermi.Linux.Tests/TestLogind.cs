namespace Thermi.Linux.Tests;

/// <summary>
/// A system bus of the test's own, on which logind's name answers for the caller's own session, <c>session/self</c>, as a
/// remote one of the kind the test sets: a login over the network, as sshd's, or a remote desktop's, as xrdp's. The
/// PC's logind tells a test process it runs in no session, and only a real network login makes it say remote.
/// </summary>
internal sealed class TestLogind
{
    // GLib from Python serves the session's two properties logind's clients read, its kind read anew at each call.
    private const string Code = """
        import sys, gi
        from gi.repository import Gio, GLib
        XML = '''<node><interface name="org.freedesktop.login1.Session">
          <property name="Remote" type="b" access="read"/>
          <property name="Type" type="s" access="read"/>
        </interface></node>'''
        def get(bus, sender, path, interface, name):
            with open(sys.argv[2]) as kind:
                return GLib.Variant('b', True) if name == 'Remote' else GLib.Variant('s', kind.read().strip())
        flags = Gio.DBusConnectionFlags.AUTHENTICATION_CLIENT | Gio.DBusConnectionFlags.MESSAGE_BUS_CONNECTION
        bus = Gio.DBusConnection.new_for_address_sync(sys.argv[1], flags, None, None)
        bus.register_object('/org/freedesktop/login1/session/self', Gio.DBusNodeInfo.new_for_xml(XML).interfaces[0], None, get, None)
        Gio.bus_own_name_on_connection(bus, 'org.freedesktop.login1', 0, lambda *_: print('ready', flush=True), None)
        GLib.MainLoop().run()
        """;

    private readonly string _kind;

    private TestLogind(string kind, string address)
    {
        _kind = kind;
        Variables = new Dictionary<string, string> { ["DBUS_SYSTEM_BUS_ADDRESS"] = address };
    }

    /// <summary>What a program of the session is started with to ask this logind in place of the PC's.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; }

    /// <summary>Serves logind on a bus of its own in <paramref name="session"/>, and returns once it holds logind's name.</summary>
    public static async Task<TestLogind> ServeAsync(OwnSession session, CancellationToken cancel)
    {
        var address = $"unix:path={Path.Combine(session.Home, "system-bus")}";
        var bus = await session.StartAsync("dbus-daemon", ["--session", "--nofork", "--print-address", $"--address={address}"], cancel: cancel)
            .ConfigureAwait(false);
        await bus.ReadyAsync(cancel).ConfigureAwait(false);
        var logind = new TestLogind(Path.Combine(session.Home, "session-type"), address);
        await logind.IsAsync("tty", cancel).ConfigureAwait(false);
        var script = Path.Combine(session.Home, "logind.py");
        await File.WriteAllTextAsync(script, Code, cancel).ConfigureAwait(false);
        var served = await session.StartAsync("python3", [script, address, logind._kind], cancel: cancel).ConfigureAwait(false);
        return await served.ReadyAsync(cancel).ConfigureAwait(false) == "ready"
            ? logind
            : throw new InvalidOperationException("The test's logind never took its name.");
    }

    /// <summary>Makes the caller's session one of logind's <paramref name="type"/>, as tty for SSH's or x11 for xrdp's.</summary>
    public Task IsAsync(string type, CancellationToken cancel) => File.WriteAllTextAsync(_kind, type, cancel);
}
