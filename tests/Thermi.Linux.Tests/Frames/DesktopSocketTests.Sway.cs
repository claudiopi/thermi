using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.Linux.Frames;
using Thermi.Linux.Sensors;
using Thermi.Linux.Sway;

namespace Thermi.Linux.Tests.Frames;

public sealed partial class DesktopSocketTests
{
    public enum SwayAnswer
    {
        Recorded,
        NoTree,
        TooLong,
    }

    // Sway 1.11 on two outputs, as `swaymsg -t get_tree` printed it (2026-12-08): on the first, a window alone with its
    // title bar; on the second, two windows stacked, one in front, which fill their workspace, and a floating one with the
    // keys, which comes first; and, on a workspace not shown, tabbed, a window and a stack of two, which fill it too.
    private static readonly ToldWindow[] SwayTold =
    [
        new(3936152, 1, Fills: false, Focused: true, Shown: true),
        new(3935657, 0, Fills: true, Focused: false, Shown: true),
        new(3935727, 1, Fills: true, Focused: false, Shown: false),
        new(3936075, 1, Fills: true, Focused: false, Shown: true),
        new(3936225, 1, Fills: true, Focused: false, Shown: false),
        new(3936302, 1, Fills: true, Focused: false, Shown: false),
        new(3936667, 1, Fills: true, Focused: false, Shown: false),
    ];

    // An answer to another ask than the tree's.
    private static readonly byte[] NoTree = "[{\"success\": false}]"u8.ToArray();

    // What Sway answers: its tree as recorded; an answer of another shape, as to another ask; or a tree longer than the
    // longest answer read, which no Sway sends. Neither of the last two tells a window.
    [Theory(Timeout = Bound.Test)] // Rows: each a way an answer is read, or refused.
    [InlineData(SwayAnswer.Recorded)]
    [InlineData(SwayAnswer.NoTree)]
    [InlineData(SwayAnswer.TooLong)]
    public async Task SwayTellsTheAppsWindows(SwayAnswer answer)
    {
        var cancel = TestContext.Current.CancellationToken;
        var tree = await File.ReadAllBytesAsync(Path.Combine(Built.Root, "tests", "Thermi.Tests", "Recordings", "Desktops", "sway-1.11-tree.json"), cancel);
        byte[] payload = answer switch
        {
            SwayAnswer.Recorded => tree,
            SwayAnswer.NoTree => NoTree,
            SwayAnswer.TooLong => [.. tree, .. Enumerable.Repeat((byte)' ', 1024 * 1024)],
            _ => throw new ArgumentOutOfRangeException(nameof(answer)),
        };
        var told = await ToldAsync(
            "sway-ipc.sock",
            (listener, serve) => ServeSwayAsync(listener, payload, serve),
            (socket, processes, time) => new SwayApps(socket, processes, time, NullLogger.Instance),
            cancel);

        Assert.Equal(answer == SwayAnswer.Recorded ? SwayTold : [], told);
    }

    // The socket SWAYSOCK names comes first; without it, the person's own of the Sway that runs, past another user's and
    // the one a crashed Sway left; and none once it ends.
    [Fact(Timeout = Bound.Test)]
    public async Task SwaysSocketIsTheOneThatRuns()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var sway = await RunningAsAsync(session, "sway", cancel);
        var runtime = session.RuntimeFolder;
        // Root's socket, another user's, sorts before the person's own.
        var own = SocketFeed.OwnUserId() ?? throw new InvalidOperationException("The test runs as no user.");
        string[] sockets = [SwaySocket(runtime, 0, sway.Id), SwaySocket(runtime, own, Environment.ProcessId), SwaySocket(runtime, own, sway.Id)];
        foreach (var socket in sockets)
        {
            await File.WriteAllBytesAsync(socket, [], cancel);
        }

        var named = SwayApps.Find(runtime, sockets[1])?.ToString();
        var found = SwayApps.Find(runtime, null)?.ToString();
        sway.Kill();
        await sway.WaitForExitAsync(cancel);
        var gone = SwayApps.Find(runtime, null);

        Assert.Equal([sockets[1], sockets[2]], [named, found]);
        Assert.Null(gone);
    }

    private static string SwaySocket(string runtime, uint user, int process) =>
        Path.Combine(runtime, string.Create(CultureInfo.InvariantCulture, $"sway-ipc.{user}.{process}.sock"));

    // As Sway does: a header of its magic, the payload's length and the ask's type, then the payload.
    private static async Task ServeSwayAsync(Socket listener, byte[] payload, CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                using var asked = await listener.AcceptAsync(cancel);
                var ask = new byte[14];
                await asked.ReceiveAsync(ask, SocketFlags.None, cancel);
                var header = new byte[14];
                Encoding.ASCII.GetBytes("i3-ipc", header);
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(6), payload.Length);
                ask.AsSpan(10).CopyTo(header.AsSpan(10));
                await asked.SendAsync(header, SocketFlags.None, cancel);
                await asked.SendAsync(payload, SocketFlags.None, cancel);
                asked.Shutdown(SocketShutdown.Both);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The listener closed as the test ended.
        }
    }
}
