using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.Linux.Frames;
using Thermi.Linux.Hyprland;

namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// The apps' windows a compositor tells over its IPC socket, for the game in front (<c>docs/specs/007-fps-linux/spec.md</c>,
/// R2), read from what a real one answered, served on a socket of the test's own.
/// </summary>
[Trait("Page", "None")]
public sealed partial class DesktopSocketTests
{
    public enum Answer
    {
        Recorded,
        NoneFocused,
        Grouped,
        Floating,
        Before042,
        Error,
        TooLong,
    }

    // Hyprland 0.57.2 on two monitors, as `hyprctl -j clients` and `monitors` printed them (2026-12-08): a window alone on
    // the first monitor's workspace with the keys; on the second's, two tiled and one floating; and one full screen on a
    // workspace no monitor shows. Each comes in the order it last had the keys, and the window that had them last keeps its
    // place where its monitor then shows an empty workspace, which takes the keys from every window.
    private static readonly ToldWindow[] Told =
    [
        new(775, 0, Fills: true, Focused: true, Shown: true),
        new(875, 1, Fills: false, Focused: false, Shown: true),
        new(909, 1, Fills: true, Focused: false, Shown: false),
        new(843, 1, Fills: false, Focused: false, Shown: true),
        new(810, 1, Fills: false, Focused: false, Shown: true),
    ];

    // The same Hyprland later: a group of three on the special workspace, shown over the first monitor's, whose member in
    // front has the keys; and, on a workspace no monitor shows, a window maximized beside another.
    private static readonly ToldWindow[] Grouped =
    [
        new(7951, 0, Fills: true, Focused: true, Shown: true),
        new(7921, 0, Fills: true, Focused: false, Shown: false),
        new(7887, 0, Fills: true, Focused: false, Shown: false),
        new(7850, 0, Fills: true, Focused: false, Shown: false),
        new(7818, 0, Fills: false, Focused: false, Shown: false),
    ];

    // And later: a window alone on its workspace, which fills it, beside a floating one with the keys, which does not; and
    // one on a workspace no monitor shows, which took no keys as it opened.
    private static readonly ToldWindow[] Floating =
    [
        new(8368, 0, Fills: false, Focused: true, Shown: true),
        new(8337, 0, Fills: true, Focused: false, Shown: true),
        new(8400, 0, Fills: true, Focused: false, Shown: false),
    ];

    // What Hyprland answers: its windows as recorded, again once the first monitor shows an empty workspace, later grouped,
    // and later beside a floating one; the grouped in the shape of an earlier Hyprland; an error's text, as to an ask an
    // earlier Hyprland lacks; or the windows past the longest answer read, which no Hyprland sends. Neither of the last two
    // tells a window.
    [Theory(Timeout = Bound.Test)] // Rows: each a way an answer is read, or refused.
    [InlineData(Answer.Recorded)]
    [InlineData(Answer.NoneFocused)]
    [InlineData(Answer.Grouped)]
    [InlineData(Answer.Floating)]
    [InlineData(Answer.Before042)]
    [InlineData(Answer.Error)]
    [InlineData(Answer.TooLong)]
    public async Task HyprlandTellsTheAppsWindows(Answer answer)
    {
        var cancel = TestContext.Current.CancellationToken;
        var (scene, monitors) = answer switch
        {
            Answer.NoneFocused => ("", "-empty"),
            Answer.Grouped or Answer.Before042 => ("-grouped", "-special"),
            Answer.Floating => ("-floating", "-floating"),
            Answer.Recorded or Answer.Error or Answer.TooLong => ("", ""),
            _ => throw new ArgumentOutOfRangeException(nameof(answer)),
        };
        var clients = await File.ReadAllTextAsync(Recording("clients" + scene), cancel);
        var answers = new Dictionary<string, string>
        {
            ["j/clients"] = answer switch
            {
                Answer.Recorded or Answer.NoneFocused or Answer.Grouped or Answer.Floating => clients,
                Answer.Before042 => Earlier(clients),
                Answer.Error => "unknown request",
                Answer.TooLong => clients + new string(' ', 1024 * 1024),
                _ => throw new ArgumentOutOfRangeException(nameof(answer)),
            },
            ["j/monitors"] = await File.ReadAllTextAsync(Recording("monitors" + monitors), cancel),
        };
        var told = await ToldAsync(
            ".socket.sock",
            (listener, serve) => ServeAsync(listener, answers, serve),
            (socket, processes, time) => new HyprlandApps(socket, processes, time, NullLogger.Instance),
            cancel);

        Assert.Equal(answer switch
        {
            Answer.Recorded => Told,
            Answer.NoneFocused => [Told[0] with { Focused = false, Shown = false }, .. Told[1..]],
            Answer.Grouped or Answer.Before042 => Grouped,
            Answer.Floating => Floating,
            Answer.Error or Answer.TooLong => [],
            _ => throw new ArgumentOutOfRangeException(nameof(answer)),
        }, told);
    }

    // The socket is the one of the Hyprland that runs: the folder the variable names, while its lock names a Hyprland that
    // runs, here as NixOS's wrapper, before another's; or, as the variable names the folder a crashed one left, whose lock
    // names a process that is no Hyprland, as one that took its number since, the folder of one that runs; and none once it
    // ends.
    [Fact(Timeout = Bound.Test)]
    public async Task HyprlandsSocketIsTheOneThatRuns()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        // The kernel cuts a process's name at 15 characters.
        var hyprland = await RunningAsAsync(session, ".Hyprland-wrapped", cancel);
        var instances = Path.Combine(session.RuntimeFolder, "hypr");
        await LockAsync(Path.Combine(instances, "crashed"), Environment.ProcessId, cancel);
        await LockAsync(Path.Combine(instances, "first"), hyprland.Id, cancel);
        await LockAsync(Path.Combine(instances, "second"), hyprland.Id, cancel);

        var named = HyprlandApps.Find(session.RuntimeFolder, "second")?.ToString();
        var found = HyprlandApps.Find(session.RuntimeFolder, "crashed")?.ToString();
        hyprland.Kill();
        await hyprland.WaitForExitAsync(cancel);
        var gone = HyprlandApps.Find(session.RuntimeFolder, "second");

        Assert.Equal(
            [Path.Combine(instances, "second", ".socket.sock"), Path.Combine(instances, "first", ".socket.sock")], [named, found]);
        Assert.Null(gone);
    }

    // Asks a desktop of the test's own socket, served as the desktop serves it.
    private static async Task<IReadOnlyList<ToldWindow>> ToldAsync(
        string socket,
        Func<Socket, CancellationToken, Task> serve,
        Func<UnixDomainSocketEndPoint, AppProcesses, TimeProvider, SocketApps> desktop,
        CancellationToken cancel)
    {
        var folder = Directory.CreateTempSubdirectory("thermi-desktop-");
        try
        {
            var path = Path.Combine(folder.FullName, socket);
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen();
            var serving = serve(listener, cancel);
            // A clock that never moves, as the ask's bound is no part of what it reads.
            var time = new FakeTimeProvider();
            var told = await desktop(new UnixDomainSocketEndPoint(path), new AppProcesses(time), time).AskAsync();
            listener.Close();
            await serving;
            return told;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // A script runs under the name it is given, as the compositor would, and says it runs once it does.
    internal static async Task<SessionProcess> RunningAsAsync(OwnSession session, string name, CancellationToken cancel)
    {
        var program = Path.Combine(session.RuntimeFolder, name);
        await File.WriteAllTextAsync(program, "#!/bin/sh\necho running\nsleep 999 &\nwait\n", cancel);
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var running = await session.StartAsync(program, [], cancel: cancel);
        await running.ReadyAsync(cancel);
        return running;
    }

    private static Task LockAsync(string folder, int process, CancellationToken cancel)
    {
        Directory.CreateDirectory(folder);
        return File.WriteAllTextAsync(Path.Combine(folder, "hyprland.lock"), $"{process.ToString(CultureInfo.InvariantCulture)}\nwayland-1\n", cancel);
    }

    private static string Recording(string ask) =>
        Path.Combine(Built.Root, "tests", "Thermi.Tests", "Recordings", "Desktops", $"hyprland-0.57-{ask}.json");

    // As Hyprland does: each connection asks once, and its answer ends as the connection closes.
    private static async Task ServeAsync(Socket listener, Dictionary<string, string> answers, CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                using var asked = await listener.AcceptAsync(cancel);
                var ask = new byte[256];
                var length = await asked.ReceiveAsync(ask, SocketFlags.None, cancel);
                await asked.SendAsync(Encoding.UTF8.GetBytes(answers[Encoding.ASCII.GetString(ask, 0, length)]), SocketFlags.None, cancel);
                asked.Shutdown(SocketShutdown.Both);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The listener closed as the test ended.
        }
    }

    // As Hyprland before 0.42 says them: full screen as true or false, and hidden where 0.57 says visible; and -1, for a
    // window not in its focus history, here the one that had the keys longest ago.
    private static string Earlier(string clients)
    {
        var windows = JsonNode.Parse(clients)!.AsArray();
        foreach (var window in windows.Select(window => window!.AsObject()))
        {
            window["fullscreen"] = window["fullscreen"]!.GetValue<int>() != 0;
            window["hidden"] = !window["visible"]!.GetValue<bool>();
            window.Remove("visible");
            if (window["focusHistoryID"]!.GetValue<int>() == windows.Count - 1)
            {
                window["focusHistoryID"] = -1;
            }
        }

        return windows.ToJsonString();
    }
}
