using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Thermi.Linux.Frames;

namespace Thermi.Linux.Hyprland;

/// <summary>
/// The apps' windows on Hyprland, from its clients and monitors over its IPC socket, each asked on a connection of its own,
/// which Hyprland closes once it answered. Its clients have no stacking order, so the windows come in the order they last
/// had the keys.
/// </summary>
internal sealed class HyprlandApps(UnixDomainSocketEndPoint socket, AppProcesses processes, TimeProvider time, ILogger log)
    : SocketApps(socket, processes, time, log)
{
    private const string SocketName = ".socket.sock";

    /// <summary>The socket of the person's Hyprland that runs, as <see cref="Find(string?, string?)"/> finds it from the environment.</summary>
    public static UnixDomainSocketEndPoint? Find() =>
        Find(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE"));

    /// <summary>
    /// The socket of the person's Hyprland that runs: the instance <paramref name="signature"/> names, or one whose lock names
    /// a Hyprland that runs, in the <paramref name="runtime"/> folder; null for none.
    /// </summary>
    public static UnixDomainSocketEndPoint? Find(string? runtime, string? signature)
    {
        // A program the session's systemd started may have no HYPRLAND_INSTANCE_SIGNATURE, or one of an earlier session;
        // Hyprland leaves its instance's folder behind when it crashes.
        if (runtime is not { Length: > 0 })
        {
            return null;
        }

        var instances = Path.Combine(runtime, "hypr");
        string[] named = signature is { Length: > 0 } && !signature.Contains('/', StringComparison.Ordinal) ? [Path.Combine(instances, signature)] : [];
        return named.Concat(Instances(instances).Order(StringComparer.Ordinal))
            .Where(Runs).Select(folder => EndPoint(Path.Combine(folder, SocketName))).FirstOrDefault(point => point is not null);
    }

    protected override string Desktop => "Hyprland";

    private static string[] Instances(string folder)
    {
        try
        {
            return Directory.GetDirectories(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // The lock's first line is the process of the Hyprland that made the folder, started as Hyprland, as hyprland, or by a
    // wrapper as NixOS's, .Hyprland-wrapped.
    private static bool Runs(string folder)
    {
        try
        {
            return File.ReadLines(Path.Combine(folder, "hyprland.lock")).FirstOrDefault() is { } line
                && int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var process)
                && AppProcesses.Command(process) is { } name && name.TrimStart('.').StartsWith("Hyprland", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // An answer of another shape, as an error's text, throws as it is read.
    protected override async Task<ToldWindow[]> TellAsync(Func<Task<Socket>> connect, CancellationToken late)
    {
        using var clients = JsonDocument.Parse(await AnswerAsync(connect, "j/clients", late));
        using var monitors = JsonDocument.Parse(await AnswerAsync(connect, "j/monitors", late));
        return Read(clients.RootElement, monitors.RootElement);
    }

    private static async Task<byte[]> AnswerAsync(Func<Task<Socket>> connect, string ask, CancellationToken late)
    {
        using var hyprland = await connect();
        await hyprland.SendAsync(Encoding.ASCII.GetBytes(ask), SocketFlags.None, late);
        using var answer = new MemoryStream();
        var read = new byte[64 * 1024];
        for (int got; (got = await hyprland.ReceiveAsync(read, SocketFlags.None, late)) > 0;)
        {
            await answer.WriteAsync(read.AsMemory(0, got), late);
            if (answer.Length > LongestAnswer)
            {
                throw new IOException("Its answer is too long.");
            }
        }

        return answer.ToArray();
    }

    // A workspace is told by its name, as a special one has no number. A window shows where its workspace is its monitor's,
    // or the special one over it, unless it is not visible, as Hyprland 0.57 says of a group's other members and a window
    // a maximized one covers, and earlier ones say hidden of a group's other members. It fills its monitor full screen,
    // maximized, or as the only tile on its workspace, a group being one, as on Sway. A window that never had the keys has
    // no place in the focus history, -1, and comes last.
    private static ToldWindow[] Read(JsonElement clients, JsonElement monitors)
    {
        var shown = monitors.EnumerateArray()
            .SelectMany(monitor => new[] { "activeWorkspace", "specialWorkspace" }.Select(workspace =>
                (Monitor: monitor.GetProperty("id").GetInt32(), Workspace: monitor.GetProperty(workspace).GetProperty("name").GetString())))
            .Where(shows => shows.Workspace is { Length: > 0 })
            .ToHashSet();
        var windows = clients.EnumerateArray()
            .Select(client => (Client: client, Workspace: client.GetProperty("workspace").GetProperty("name").GetString()))
            .ToArray();
        var tiles = windows.Where(window => !window.Client.GetProperty("floating").GetBoolean())
            .GroupBy(window => window.Workspace).ToDictionary(workspace => workspace.Key ?? "", workspace => workspace.Select(Tile).Distinct().Count());
        return [.. windows.OrderBy(window => (uint)window.Client.GetProperty("focusHistoryID").GetInt32()).Take(MostWindows).Select(window =>
        {
            var client = window.Client;
            var monitor = client.GetProperty("monitor").GetInt32();
            var showing = shown.Contains((monitor, window.Workspace)) && (client.TryGetProperty("visible", out var visible)
                ? visible.GetBoolean()
                : !(client.TryGetProperty("hidden", out var hidden) && hidden.GetBoolean()));
            var fills = FullScreen(client.GetProperty("fullscreen"))
                || (!client.GetProperty("floating").GetBoolean() && tiles[window.Workspace ?? ""] == 1);
            return new ToldWindow(client.GetProperty("pid").GetInt32(), monitor, fills,
                showing && client.GetProperty("focusHistoryID").GetInt32() == 0, showing);
        })];
    }

    // A group's members are one tile, told by its first member.
    private static string? Tile((JsonElement Client, string? Workspace) window) =>
        window.Client.GetProperty("grouped").EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.String } first
            ? first.GetString()
            : window.Client.GetProperty("address").GetString();

    // Hyprland before 0.42 says full screen as true or false; since, as its mode, 0 for none.
    private static bool FullScreen(JsonElement fullscreen) =>
        fullscreen.ValueKind == JsonValueKind.True || (fullscreen.ValueKind == JsonValueKind.Number && fullscreen.GetInt32() != 0);
}
