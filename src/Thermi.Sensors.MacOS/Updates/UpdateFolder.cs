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
    public static UpdateFolder OfPerson() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "thermi"));

    public string Update => Path.Combine(top, "update");

    /// <summary>The socket a new app's service is probed on, short enough for macOS wherever the app is.</summary>
    public string Probe => Path.Combine(Update, "probe.sock");

    /// <summary>The app before the last update, which a withdrawn version goes back to.</summary>
    public string Previous => Path.Combine(top, "previous", "thermi.app");

    /// <summary>Where the app a swap replaced waits, beside <see cref="Previous"/>, until the new one answered in place.</summary>
    public string Keeping => Path.Combine(top, "previous", "keeping", "thermi.app");

    /// <summary>The state and the check's lock, which the settings window reaches too.</summary>
    public UpdateStateFile State { get; } = new(Path.Combine(top, "update"));

    public UpdateState Read() => State.Read();

    public void Write(UpdateState state) => State.Write(state);

    /// <summary>Held through a check; null while another check, or the window's choice, holds it.</summary>
    public FileStream? Hold() => State.Hold();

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
