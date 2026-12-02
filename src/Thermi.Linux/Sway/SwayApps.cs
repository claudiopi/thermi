using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Thermi.Linux.Frames;

namespace Thermi.Linux.Sway;

/// <summary>
/// The apps' windows on Sway, from its tree, which its IPC socket tells any program of the person's: asked again each
/// front, off the main loop, which reads the last answer. Sway's tree has no stacking order, so the window with the keys
/// comes first, then the shown ones.
/// </summary>
internal sealed class SwayApps(string socket, AppProcesses processes, TimeProvider time) : ToldApps(processes)
{
    // "i3-ipc", the payload's length and the message's type, GET_TREE.
    private const string Magic = "i3-ipc";
    private const int Header = 14;
    private const uint GetTree = 4;
    private const int LongestTree = 8 * 1024 * 1024;
    private const int MostWindows = 256;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(1);

    private volatile bool _asking;

    /// <summary>The socket of the Sway this session runs: its variable's, or the one Sway made for this user in the runtime folder.</summary>
    public static string? Find()
    {
        if (Environment.GetEnvironmentVariable("SWAYSOCK") is { Length: > 0 } named)
        {
            return File.Exists(named) ? named : null;
        }

        // A program the session's systemd started has no SWAYSOCK. Sway names it sway-ipc.<user>.<pid>.sock, and leaves it
        // behind when it crashes: the one whose Sway still runs.
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        return runtime is { Length: > 0 } && Directory.Exists(runtime)
            ? Directory.GetFiles(runtime, "sway-ipc.*.sock").FirstOrDefault(file => Runs(Path.GetFileName(file)))
            : null;
    }

    protected override void Ask()
    {
        if (!_asking)
        {
            _asking = true;
            _ = Task.Run(AskAsync);
        }
    }

    private static bool Runs(string file)
    {
        var parts = file.Split('.');
        return parts.Length == 4 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var process)
            && Directory.Exists($"/proc/{process}");
    }

    // A tree that is no tree of Sway's shape, or a socket that fails or answers late, leaves no windows.
    private async Task AskAsync()
    {
        try
        {
            using var late = new CancellationTokenSource(Wait, time);
            using var sway = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await sway.ConnectAsync(new UnixDomainSocketEndPoint(socket), late.Token);
            var ask = new byte[Header];
            Encoding.ASCII.GetBytes(Magic, ask);
            BinaryPrimitives.WriteUInt32LittleEndian(ask.AsSpan(10), GetTree);
            await sway.SendAsync(ask, SocketFlags.None, late.Token);
            var header = await ReadAsync(sway, Header, late.Token);
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(6));
            if (Encoding.ASCII.GetString(header, 0, Magic.Length) != Magic || length is < 0 or > LongestTree)
            {
                Told = [];
                return;
            }

            using var tree = JsonDocument.Parse(await ReadAsync(sway, length, late.Token));
            Told = Read(tree.RootElement);
        }
        catch (Exception ex) when (ex is SocketException or IOException or JsonException or InvalidOperationException
            or KeyNotFoundException or FormatException or OperationCanceledException)
        {
            Told = [];
        }
        finally
        {
            _asking = false;
        }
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

    // Each output's windows, the output by its place among Sway's, past its scratchpad, __i3; a window fills its output
    // full screen, or as the only one on its workspace, as a maximized one does elsewhere.
    private static ToldWindow[] Read(JsonElement root)
    {
        var outputs = root.GetProperty("nodes").EnumerateArray().Where(output => output.GetProperty("name").GetString() != "__i3").ToList();
        var windows = outputs.SelectMany((output, monitor) => output.GetProperty("nodes").EnumerateArray()
                .SelectMany(workspace => Leaves(workspace).Select(window => Told(window, monitor, workspace.GetProperty("rect")))))
            .Take(MostWindows);
        return [.. windows.OrderByDescending(window => window.Focused)];
    }

    private static IEnumerable<JsonElement> Leaves(JsonElement node)
    {
        var children = Children(node, "nodes").Concat(Children(node, "floating_nodes")).ToList();
        return children.Count == 0
            ? node.TryGetProperty("pid", out var process) && process.GetInt32() > 0 ? [node] : []
            : children.SelectMany(Leaves);
    }

    private static IEnumerable<JsonElement> Children(JsonElement node, string name) =>
        node.TryGetProperty(name, out var children) ? children.EnumerateArray() : [];

    private static ToldWindow Told(JsonElement window, int monitor, JsonElement room)
    {
        var rect = window.GetProperty("rect");
        var fills = window.GetProperty("fullscreen_mode").GetInt32() != 0
            || (rect.GetProperty("width").GetInt32() >= room.GetProperty("width").GetInt32()
                && rect.GetProperty("height").GetInt32() >= room.GetProperty("height").GetInt32());
        return new ToldWindow(
            window.GetProperty("pid").GetInt32(), monitor, fills, window.GetProperty("focused").GetBoolean(),
            window.TryGetProperty("visible", out var visible) && visible.GetBoolean());
    }
}
