using System.Text;
using Thermi.Core.Updates;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// The updates' state in <c>update/state.json</c> and the lock a check holds beside it, which the service's updater and the
/// settings window share, built into both: the window writes the person's switch and channel only while it holds the lock,
/// as a check writes the state it read as it ends, over any choice written meanwhile.
/// </summary>
internal sealed class UpdateStateFile(string update)
{
    private const UnixFileMode PersonOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>How long a choice waits for a check to let go of the lock: a download on a slow network may hold it longer.</summary>
    public static readonly TimeSpan LockWait = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan LockTry = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The person's folder of thermi's updates, <c>~/Library/Application Support/thermi</c>, from their home alone: a build
    /// tried with a profile of its own, as <c>APPDATA</c> names one, still reads and writes the state the service reads.
    /// </summary>
    public static string PersonTop { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "thermi");

    /// <summary>The person's own state, which the service, the window and the notice of a new version all read.</summary>
    public static UpdateStateFile OfPerson { get; } = new(Path.Combine(PersonTop, "update"));

    private string StatePath => Path.Combine(update, UpdateState.FileName);

    public UpdateState Read() => UpdateState.Read(File.Exists(StatePath) ? File.ReadAllText(StatePath) : null);

    /// <summary>The state as <see cref="Read"/> finds it, or none where it cannot be read now, which turns nothing off.</summary>
    public UpdateState ReadOrNone()
    {
        try
        {
            return Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new UpdateState();
        }
    }

    /// <summary>
    /// Writes the state whole or not at all, as a power cut midway leaves the one before: on the disk itself before the
    /// rename, or the rename could land first and leave an empty file.
    /// </summary>
    public void Write(UpdateState state)
    {
        Directory.CreateDirectory(update, PersonOnly);
        var written = StatePath + ".new";
        using (var file = new FileStream(written, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(Encoding.UTF8.GetBytes(state.Write()));
            file.Flush(flushToDisk: true);
        }

        File.Move(written, StatePath, overwrite: true);
    }

    /// <summary>
    /// Held through a check, so the service launchd started and one run by hand with <c>--check-updates</c> never swap the
    /// app at once, and through a choice the window writes; null while another holds it.
    /// </summary>
    public FileStream? Hold()
    {
        Directory.CreateDirectory(update, PersonOnly);
        try
        {
            return new FileStream(Path.Combine(update, "check.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the person's <paramref name="change"/> once no check holds the lock, trying again on <paramref name="time"/>:
    /// false, with nothing written, when one held it through <see cref="LockWait"/>, for the person to try again.
    /// </summary>
    public async Task<bool> ChangeAsync(Func<UpdateState, UpdateState> change, TimeProvider time, CancellationToken cancel = default)
    {
        var since = time.GetTimestamp();
        var held = Hold();
        while (held is null && time.GetElapsedTime(since) < LockWait)
        {
            await Task.Delay(LockTry, time, cancel);
            held = Hold();
        }

        using (held)
        {
            if (held is null)
            {
                return false;
            }

            Write(change(Read()));
            return true;
        }
    }
}
