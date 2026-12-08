using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Thermi.Linux.Frames;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Sway;

/// <summary>
/// The apps' windows on Sway, from its tree over its IPC socket. The tree has no stacking order, so the window with the
/// keys comes first.
/// </summary>
internal sealed class SwayApps(UnixDomainSocketEndPoint socket, AppProcesses processes, TimeProvider time, ILogger log)
    : SocketApps(socket, processes, time, log)
{
    // The header is the magic, the payload's length and the message's type, 4 bytes each after the magic's 6.
    private const string Magic = "i3-ipc";
    private const int Header = 14;
    private const uint GetTree = 4;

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
        // SWAYSOCK may name a socket of Sway's own choosing, which only its peer, checked as it connects, vouches for.
        string[] named = Environment.GetEnvironmentVariable("SWAYSOCK") is { Length: > 0 } swaysock && File.Exists(swaysock) ? [swaysock] : [];
        return named.Concat(found.Order(StringComparer.Ordinal).Where(Runs)).Select(EndPoint).FirstOrDefault(point => point is not null);
    }

    protected override string Desktop => "Sway";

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
        && AppProcesses.Command(pid) == "sway";

    // An answer that is no tree of Sway's shape throws as it is read.
    protected override async Task<ToldWindow[]> TellAsync(Func<Task<Socket>> connect, CancellationToken late)
    {
        using var sway = await connect();
        var ask = new byte[Header];
        Encoding.ASCII.GetBytes(Magic, ask);
        BinaryPrimitives.WriteUInt32LittleEndian(ask.AsSpan(10), GetTree);
        await sway.SendAsync(ask, SocketFlags.None, late);
        var header = await ReadAsync(sway, Header, late);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(6));
        if (Encoding.ASCII.GetString(header, 0, Magic.Length) != Magic || length is < 0 or > LongestAnswer)
        {
            throw new IOException("Its answer is no tree.");
        }

        using var tree = JsonDocument.Parse(await ReadAsync(sway, length, late));
        return Read(tree.RootElement);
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
}
