using System.Text;
using Thermi.Core.Updates;
using Thermi.Sensors.Windows.Updates;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// The person's folder of thermi's updates on a Mac, in <c>~/Library/Application Support/thermi</c>: the state in
/// <c>update/state.json</c>, as Windows' service keeps it, its downloads, and the previous app kept whole for going back.
/// Only the person's own processes write any of it, as they may write their <c>thermi.app</c> itself.
/// </summary>
internal sealed class UpdateFolder(string top)
{
    private const UnixFileMode PersonOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public static UpdateFolder OfPerson() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "thermi"));

    public string Update => Path.Combine(top, "update");

    /// <summary>The socket a new app's service is probed on, short enough for macOS wherever the app is.</summary>
    public string Probe => Path.Combine(Update, "probe.sock");

    /// <summary>The app before the last update, which a withdrawn version goes back to.</summary>
    public string Previous => Path.Combine(top, "previous", "thermi.app");

    /// <summary>Where the app a swap replaced waits, beside <see cref="Previous"/>, until the new one answered in place.</summary>
    public string Keeping => Path.Combine(top, "previous", "keeping", "thermi.app");

    private string StatePath => Path.Combine(Update, UpdateState.FileName);

    public UpdateState Read() => UpdateState.Read(File.Exists(StatePath) ? File.ReadAllText(StatePath) : null);

    /// <summary>
    /// Writes the state whole or not at all, as a power cut midway leaves the one before: on the disk itself before the
    /// rename, or the rename could land first and leave an empty file.
    /// </summary>
    public void Write(UpdateState state)
    {
        Directory.CreateDirectory(Update, PersonOnly);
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
    /// app at once; null while another holds it.
    /// </summary>
    public FileStream? Hold()
    {
        Directory.CreateDirectory(Update, PersonOnly);
        try
        {
            return new FileStream(Path.Combine(Update, "check.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Deletes the downloads a check left when it was killed, as a Mac deletes a file on close only when it is closed.</summary>
    public void Sweep()
    {
        if (!Directory.Exists(Update))
        {
            return;
        }

        foreach (var left in Directory.EnumerateFiles(Update, "download-*.zip"))
        {
            Delete(left);
        }
    }

    /// <summary>Deletes a file or a folder, if it can: one left is swept at the next check, and a check never fails for it.</summary>
    public static void Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
            else
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Swept at the next check.
        }
    }

    public FileStream Download() => ManifestClient.NewZip(Update);
}
