using System.Security;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// A server of another user's, nobody, whose socket launchd holds, as it holds every user's agents': it binds the socket as
/// root, so the kernel tells root at its other end, as it does for the person's own service, and gives its file to nobody.
/// No user but the tests' may load a job in launchd as another, so it is a daemon of launchd's system domain, run as nobody,
/// loaded and taken out with sudo, which the CI's runner gives the tests. It serves recorded lines to whoever connects, from
/// a folder of the test's own under <c>/private/tmp</c>, which anyone may enter and only its owner empty.
/// </summary>
internal sealed class HeldImpostor : IAsyncDisposable
{
    // Takes the socket launchd holds for it, and writes the lines to each client.
    private const string Script = """
        import ctypes, socket, sys
        libc = ctypes.CDLL(None)
        fds = ctypes.POINTER(ctypes.c_int)()
        count = ctypes.c_size_t()
        if libc.launch_activate_socket(b'Listener', ctypes.byref(fds), ctypes.byref(count)) != 0:
            sys.exit(1)
        server = socket.socket(fileno=fds[0])
        lines = open(sys.argv[1], 'rb').read()
        while True:
            client, _ = server.accept()
            try:
                client.sendall(lines)
            except OSError:
                pass  # A client that refuses hangs up before the lines are all sent.
            client.close()
        """;

    // Anyone may open the socket, 0666, so the person reaches it.
    private const string Plist = """
        <?xml version="1.0" encoding="UTF-8"?>
        <plist version="1.0">
        <dict>
          <key>Label</key><string>LABEL</string>
          <key>UserName</key><string>nobody</string>
          <key>ProgramArguments</key><array><string>PYTHON</string><string>SCRIPT</string><string>LINES</string></array>
          <key>Sockets</key>
          <dict><key>Listener</key><dict><key>SockPathName</key><string>SOCKET</string><key>SockPathMode</key><integer>438</integer></dict></dict>
        </dict>
        </plist>
        """;

    private const UnixFileMode Shared = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute | UnixFileMode.StickyBit;

    private const UnixFileMode Readable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private readonly OwnSession _session;
    private readonly string _folder;
    private readonly string _label;

    private HeldImpostor(OwnSession session, string folder, string label)
    {
        _session = session;
        _folder = folder;
        _label = label;
    }

    /// <summary>Where it listens.</summary>
    public string Socket => Path.Combine(_folder, "held.sock");

    // launchd loads a daemon only from a plist root owns, which only root may then delete.
    private string Loaded => $"{_folder}.plist";

    public static async Task<HeldImpostor> StartAsync(OwnSession session, CancellationToken cancel)
    {
        var name = $"thermi-held-{Guid.NewGuid():N}";
        var folder = Path.Combine("/private/tmp", name);
        Directory.CreateDirectory(folder, Shared);
        File.SetUnixFileMode(folder, Shared);
        var impostor = new HeldImpostor(session, folder, $"io.github.claudiopi.thermi.tests.{name}");
        try
        {
            await impostor.LoadAsync(cancel);
            return impostor;
        }
        catch
        {
            await impostor.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _session.RunAsync("sudo", ["-n", "launchctl", "bootout", $"system/{_label}"]);
            await _session.RunAsync("sudo", ["-n", "rm", "-f", Loaded]);
        }
        finally
        {
            // The folder is the test's, so its owner may empty it, sticky as it is.
            Directory.Delete(_folder, recursive: true);
        }
    }

    private async Task LoadAsync(CancellationToken cancel)
    {
        var script = Path.Combine(_folder, "impostor.py");
        var lines = Path.Combine(_folder, "lines.json");
        var plist = Path.Combine(_folder, "impostor.plist");
        await File.WriteAllTextAsync(script, Script, cancel);
        File.Copy(Built.Recording(SensorFeed.MacMini) + ".json", lines);
        File.SetUnixFileMode(script, Readable);
        File.SetUnixFileMode(lines, Readable);
        // launchd starts a job with a PATH of the system's alone, so it runs the python the session finds.
        var python = (await _session.RunAsync("/bin/sh", ["-c", "command -v python3"], cancel: cancel)).Out.Trim();
        var text = Plist.Replace("LABEL", _label, StringComparison.Ordinal)
            .Replace("PYTHON", SecurityElement.Escape(python), StringComparison.Ordinal)
            .Replace("SCRIPT", SecurityElement.Escape(script), StringComparison.Ordinal)
            .Replace("LINES", SecurityElement.Escape(lines), StringComparison.Ordinal)
            .Replace("SOCKET", SecurityElement.Escape(Socket), StringComparison.Ordinal);
        await File.WriteAllTextAsync(plist, text, cancel);
        string[][] steps = [["install", "-o", "root", "-g", "wheel", "-m", "644", plist, Loaded], ["launchctl", "bootstrap", "system", Loaded]];
        foreach (var step in steps)
        {
            var ran = await _session.RunAsync("sudo", ["-n", .. step], cancel: cancel);
            if (ran.Exit != 0)
            {
                throw new InvalidOperationException($"sudo {string.Join(' ', step)} failed: {ran.Error}");
            }
        }
    }
}
