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

    private string StatePath => Path.Combine(update, UpdateState.FileName);

    public UpdateState Read() => UpdateState.Read(File.Exists(StatePath) ? File.ReadAllText(StatePath) : null);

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
}
