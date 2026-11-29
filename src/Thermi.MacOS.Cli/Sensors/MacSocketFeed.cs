using Microsoft.Extensions.Logging;
using Thermi.App.Sensors;
using Thermi.Core.Sensors;
using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Cli.Sensors;

/// <summary>
/// Reads <c>thermi-sensors</c>' socket on a Mac (<see cref="SensorReader"/>): the person's service's, which launchd holds in
/// their home, or the one <c>THERMI_SENSORS_SOCKET</c> names in its place, as a test's session does. The kernel tells who
/// listens on a socket, and a server the person runs is theirs. launchd, as root, listens on every user's agents' sockets,
/// wherever their plists put them: in a folder their user may not even enter, in place of a socket already there. It gives
/// each socket's file to its agent's user alone, and refuses an agent's other owner, so a socket launchd serves is the
/// person's service's only when its file is the person's, in folders no one else may change, so the file the client looks
/// at is the one it connected to (docs/adr/0021-macos.md).
/// </summary>
internal sealed class MacSocketFeed(TimeProvider time, ILogger log) : SensorReader(time, log)
{
    private const uint Root = 0;

    private const UnixFileMode OthersWrite = UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    protected override Task<(Stream Connection, bool Ours)> ConnectAsync(CancellationToken stop)
    {
        var named = SnapshotJson.MacSocketPath();
        // The folders looked at are the ones connected through, with no link left on the way for anyone to move.
        var path = Paths.Real(Path.GetDirectoryName(named)!) is { } folder ? Path.Combine(folder, Path.GetFileName(named)) : named;
        var person = User.Id;
        return ConnectAsync(path, peer => peer == person || (peer == Root && HeldFor(person, path)), stop);
    }

    private static bool HeldFor(uint person, string path) =>
        Paths.Status(path) is { Kind: PathKind.Socket } socket && socket.Owner == person && FoldersOf(path).All(folder => Closed(folder, person));

    // Only the person and root change a folder of theirs that no one else may write, or a sticky one, as /tmp is, where no
    // one moves another's file.
    private static bool Closed(string folder, uint person) =>
        Paths.Status(folder) is { Kind: PathKind.Folder } status
        && (status.Owner == person || status.Owner == Root)
        && ((status.Mode & OthersWrite) == UnixFileMode.None || status.Mode.HasFlag(UnixFileMode.StickyBit));

    private static IEnumerable<string> FoldersOf(string path)
    {
        for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            yield return folder;
        }
    }
}
