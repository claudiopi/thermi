using Thermi.Core.Updates.Choice;

namespace Thermi.Sensors.Linux.Updates;

/// <summary>
/// <c>thermi-sensors updates on|off|beta|stable</c>, which polkit's action <c>io.github.claudiopi.thermi.updates</c> lets
/// pkexec run as root behind an administrator's password (docs/adr/0042-one-switch-turns-updates-on-and-off.md,
/// docs/adr/0046-the-person-picks-the-update-channel.md): on and off turn thermi's repository file on or off, with
/// Debian's and Ubuntu's drop-in for unattended-upgrades, and beta and stable move it to that channel. Each writes nothing
/// else, and never exits 126 or 127, the codes pkexec keeps for its prompt.
/// </summary>
internal static class UpdatesVerbs
{
    public static async Task<int> RunAsync(string verb, TextWriter error)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            await error.WriteLineAsync($"thermi-sensors updates {verb} writes thermi's repository file, which only root may: run it through pkexec.");
            return 2;
        }

        return await ApplyAsync(verb, root: "", error);
    }

    /// <summary>The verb on the files under <paramref name="root"/>, the system's own where it is empty.</summary>
    internal static async Task<int> ApplyAsync(string verb, string root, TextWriter error)
    {
        var (apt, dnf) = (root + RepositoryFile.AptPath, root + RepositoryFile.DnfPath);
        try
        {
            if (RepositoryFile.Of(Text(apt), Text(dnf)) is not { } repository)
            {
                await error.WriteLineAsync($"Neither {RepositoryFile.AptPath} nor {RepositoryFile.DnfPath} is there: thermi's package added no repository.");
                return 1;
            }

            var path = repository.Kind == RepositoryKind.Apt ? apt : dnf;
            if (verb is "beta" or "stable")
            {
                Write(path, repository.Text, RepositoryFile.Move(repository.Kind, repository.Text, verb == "beta"));
                return 0;
            }

            var edit = RepositoryFile.Turn(repository.Kind, repository.Text, verb == "on");
            Write(path, repository.Text, edit.Text);
            if (edit.DropIn is { } dropIn)
            {
                KeepDropIn(root + RepositoryFile.DropInPath, dropIn);
            }

            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"thermi's repository could not be changed: {ex.Message}");
            return 1;
        }
    }

    private static string? Text(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    // Swapped in whole, with the file's own mode, so apt or dnf reading it meanwhile never sees half of it.
    private static void Write(string path, string was, string text)
    {
        if (text == was)
        {
            return;
        }

        var next = path + ".new";
        File.Delete(next);
        File.WriteAllText(next, text);
        File.SetUnixFileMode(next, File.GetUnixFileMode(path));
        File.Move(next, path, overwrite: true);
    }

    private static void KeepDropIn(string path, bool on)
    {
        if (!on)
        {
            File.Delete(path);
        }
        else if (!File.Exists(path))
        {
            File.WriteAllText(path, RepositoryFile.DropIn);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
    }
}
