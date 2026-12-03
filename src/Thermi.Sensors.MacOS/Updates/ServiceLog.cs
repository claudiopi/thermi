using System.Globalization;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// What the Mac's service says of its updates, a line each, in <c>~/Library/Logs/thermi/thermi-sensors.log</c>, where
/// Console and a bug report find it, as Windows' service says it in the event log. It keeps one older file, so it never
/// grows past twice <see cref="MaxBytes"/>. Not through an <c>ILogger</c>: the services of Linux and the Mac load no
/// logging package, which the service's memory budget leaves no room for, and say what they meet on their error output,
/// which launchd keeps nowhere for an agent; the updater's lines alone are worth a file.
/// </summary>
internal sealed class ServiceLog(string file, TimeProvider time)
{
    public const long MaxBytes = 1024 * 1024;

    public static ServiceLog OfPerson(TimeProvider time) =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "thermi", "thermi-sensors.log"), time);

    /// <summary>Adds the line; a log it cannot write loses it, as nothing the updater meets may end the service.</summary>
    public void Say(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (File.Exists(file) && new FileInfo(file).Length > MaxBytes)
            {
                File.Move(file, file + ".1", overwrite: true);
            }

            File.AppendAllText(file, string.Create(CultureInfo.InvariantCulture, $"{time.GetUtcNow():u} {line}\n"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A line lost must not end the service.
        }
    }
}
