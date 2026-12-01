using System.Security.Cryptography;
using Thermi.Sensors.Windows.Updates;

namespace Thermi.Sensors.Windows.Install;

/// <summary>
/// <c>%ProgramData%\thermi</c>, its <c>logs</c>, which every user reads, and its <c>dumps</c>, which only administrators
/// read, as the processes that run as SYSTEM or raised write them
/// (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md). The setup changes nothing where all is so already.
/// A folder that fails its check, as an earlier build's,
/// one a user made first or one with a rule added since, is never walked into, changed or emptied: it is renamed aside
/// whole, which follows no link inside, and made anew. Windows' local dumps of the service are kept only while
/// <c>dumps</c> holds.
/// </summary>
internal sealed class MachineFolders(string root, FolderAccess access, ISystemSetup system, Action<string> say)
{
    public const string Logs = "logs";

    public const string Dumps = "dumps";

    /// <summary>The prefix of a folder renamed aside, which a report copies dumps from too.</summary>
    public const string Aside = ".aside-";

    public static string Root { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "thermi");

    private string LogsPath => Path.Combine(root, Logs);

    /// <summary>
    /// Keeps or makes the folders, takes the dumps' keys off where <c>dumps</c> fails and with <paramref name="keys"/> on
    /// where it holds, and answers the logs' folder, or null when a rename or a make failed, which the event log says once
    /// and the next start tries again.
    /// </summary>
    public string? Prepare(bool keys)
    {
        var failed = new List<string>();
        var top = Kept(root, everyoneReads: true, access.AdminsOnly, "no file logs or dumps", failed);
        var logs = top is null ? null : Kept(LogsPath, everyoneReads: true, access.AdminsOnly, "no file logs", failed);
        var dumps = top is null ? null : Kept(Path.Combine(root, Dumps), everyoneReads: false, access.AdminsAlone, "no dumps", failed);
        try
        {
            if (keys || dumps is null)
            {
                system.Dumps(dumps);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            failed.Add($"Windows' local dumps of thermi-sensors.exe could not be set: {ex.Message}");
        }

        if (failed.Count > 0)
        {
            say(string.Join(" ", failed));
        }

        return logs;
    }

    /// <summary>The logs' folder where it and its parent hold, for a process that only writes there; it changes nothing.</summary>
    public string? Held() => access.AdminsOnly(root) && access.AdminsOnly(LogsPath) ? LogsPath : null;

    private string? Kept(string path, bool everyoneReads, Func<string, bool> holds, string lost, List<string> failed)
    {
        if (holds(path))
        {
            return path;
        }

        var aside = $"{path}{Aside}{Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";
        try
        {
            SetAside(path, aside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failed.Add($"{path} is not only administrators' and could not be renamed aside, so thermi keeps {lost} until the "
                + $"service starts again: {ex.Message}");
            return null;
        }

        if (access.Make(path, everyoneReads))
        {
            return path;
        }

        failed.Add($"{path} could not be made anew, so thermi keeps {lost} until the service starts again.");
        return null;
    }

    // The entry itself, a link's own name included, never what it points to; never over one that is there.
    private static void SetAside(string path, string aside)
    {
        var attributes = new FileInfo(path).Attributes;
        if ((int)attributes == -1)
        {
            return;
        }

        if (attributes.HasFlag(FileAttributes.Directory))
        {
            Directory.Move(path, aside);
        }
        else
        {
            File.Move(path, aside, overwrite: false);
        }
    }
}
