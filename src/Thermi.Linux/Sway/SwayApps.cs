using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Thermi.Core.Pipe;
using Thermi.Linux.Frames;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Sway;

/// <summary>
/// The apps' windows on Sway, from its tree over its IPC socket, which only the person's own Sway may serve. The tree has
/// no stacking order, so the window with the keys comes first.
/// </summary>
internal sealed partial class SwayApps(UnixDomainSocketEndPoint socket, AppProcesses processes, TimeProvider time, ILogger log)
    : AskedApps(processes)
{
    // The header is the magic, the payload's length and the message's type, 4 bytes each after the magic's 6.
    private const string Magic = "i3-ipc";
    private const int Header = 14;
    private const uint GetTree = 4;
    private const int LongestTree = 1024 * 1024;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(1);

    private bool _failed;

    /// <summary>
    /// The socket of the person's Sway that runs: its variable's, or the one Sway made for them in the runtime folder; null
    /// for none.
    /// </summary>
    public static UnixDomainSocketEndPoint? Find()
    {
        // A program the session's systemd started may have no SWAYSOCK, or one of an earlier session; Sway names its socket
        // sway-ipc.<user>.<pid>.sock and leaves it behind when it crashes.
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        string[] found = runtime is { Length: > 0 } ? Sockets(runtime) : [];
        string[] named = Environment.GetEnvironmentVariable("SWAYSOCK") is { Length: > 0 } swaysock ? [swaysock] : [];
        return named.Concat(found.Order(StringComparer.Ordinal)).Where(Runs).Select(EndPoint).FirstOrDefault(point => point is not null);
    }

    // The tree is read and parsed off the main loop.
    protected override Task<IReadOnlyList<ToldWindow>> AskAsync() => Task.Run(TreeAsync);

    private static string[] Sockets(string runtime)
    {
        try
        {
            return Directory.GetFiles(runtime, "sway-ipc.*.sock");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool Runs(string file) =>
        Path.GetFileName(file).Split('.') is ["sway-ipc", var user, var process, "sock"]
        && uint.TryParse(user, NumberStyles.None, CultureInfo.InvariantCulture, out var uid) && uid == SocketFeed.OwnUserId()
        && int.TryParse(process, NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
        && Program(pid) == "sway";

    private static string? Program(int process)
    {
        try
        {
            return File.ReadAllText($"/proc/{process}/comm").Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A path longer than a Unix socket's address holds is none Sway could have made.
    private static UnixDomainSocketEndPoint? EndPoint(string path)
    {
        try
        {
            return new UnixDomainSocketEndPoint(path);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // A tree that is no tree of Sway's shape, or a socket that fails or answers late, leaves no windows, and is logged as
    // it starts to.
    private async Task<IReadOnlyList<ToldWindow>> TreeAsync()
    {
        try
        {
            using var late = new CancellationTokenSource(Wait, time);
            using var sway = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await sway.ConnectAsync(socket, late.Token);
            if (PeerCredentials.UserOf(sway) is not { } user || user != SocketFeed.OwnUserId())
            {
                return Failed("another user serves the socket");
            }

            var ask = new byte[Header];
            Encoding.ASCII.GetBytes(Magic, ask);
            BinaryPrimitives.WriteUInt32LittleEndian(ask.AsSpan(10), GetTree);
            await sway.SendAsync(ask, SocketFlags.None, late.Token);
            var header = await ReadAsync(sway, Header, late.Token);
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(6));
            if (Encoding.ASCII.GetString(header, 0, Magic.Length) != Magic || length is < 0 or > LongestTree)
            {
                return Failed("its answer is no tree");
            }

            using var tree = JsonDocument.Parse(await ReadAsync(sway, length, late.Token));
            _failed = false;
            return Read(tree.RootElement);
        }
        catch (Exception ex) when (ex is SocketException or IOException or JsonException or InvalidOperationException
            or KeyNotFoundException or FormatException or OperationCanceledException)
        {
            return Failed(ex.Message);
        }
    }

    private ToldWindow[] Failed(string reason)
    {
        if (!_failed)
        {
            _failed = true;
            LogNoTree(log, reason);
        }

        return [];
    }

    private static async Task<byte[]> ReadAsync(Socket sway, int length, CancellationToken late)
    {
        var read = new byte[length];
        for (var at = 0; at < length;)
        {
            var got = await sway.ReceiveAsync(read.AsMemory(at), SocketFlags.None, late);
            at += got > 0 ? got : throw new IOException("Sway ended its answer early.");
        }

        return read;
    }

    // A window fills its output full screen or as the only one on its workspace, as a maximized one does elsewhere. The
    // tree is walked only as far as the windows kept, and the one with the keys is kept wherever it is.
    private static ToldWindow[] Read(JsonElement root)
    {
        var outputs = root.GetProperty("nodes").EnumerateArray().Where(output => output.GetProperty("name").GetString() != "__i3");
        var windows = outputs.SelectMany((output, monitor) => output.GetProperty("nodes").EnumerateArray()
            .SelectMany(workspace => Leaves(workspace).Select(window => Window(window, monitor, workspace.GetProperty("rect")))));
        return [.. windows.Where(window => window.Focused).Take(1), .. windows.Where(window => !window.Focused).Take(MostWindows - 1)];
    }

    private static IEnumerable<JsonElement> Leaves(JsonElement node)
    {
        var children = Children(node, "nodes").Concat(Children(node, "floating_nodes"));
        return children.Any()
            ? children.SelectMany(Leaves)
            : node.TryGetProperty("pid", out var process) && process.GetInt32() > 0 ? [node] : [];
    }

    private static JsonElement[] Children(JsonElement node, string name) =>
        node.TryGetProperty(name, out var children) ? [.. children.EnumerateArray()] : [];

    // A window's rect leaves out its title bar, its deco_rect.
    private static ToldWindow Window(JsonElement window, int monitor, JsonElement room)
    {
        var rect = window.GetProperty("rect");
        var title = window.TryGetProperty("deco_rect", out var deco) ? deco.GetProperty("height").GetInt32() : 0;
        var fills = window.GetProperty("fullscreen_mode").GetInt32() != 0
            || (rect.GetProperty("width").GetInt32() >= room.GetProperty("width").GetInt32()
                && rect.GetProperty("height").GetInt32() + title >= room.GetProperty("height").GetInt32());
        return new ToldWindow(
            window.GetProperty("pid").GetInt32(), monitor, fills, window.GetProperty("focused").GetBoolean(),
            window.TryGetProperty("visible", out var visible) && visible.GetBoolean());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sway tells no windows, so no game shows in front: {Reason}")]
    private static partial void LogNoTree(ILogger log, string reason);
}
