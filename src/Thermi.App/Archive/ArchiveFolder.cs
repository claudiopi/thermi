using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Thermi.App.Logging;
using Thermi.App.SettingsFile;

namespace Thermi.App.Archive;

/// <summary>
/// The archive's folder, the person's alone (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): on Windows, rules that
/// grant only the person, SYSTEM and administrators, set on the folder and protected from what its parent would hand down;
/// on Linux and macOS, mode 0700, on a folder that is no link and whose mode only its owner could set. A raised process never
/// writes it.
/// </summary>
internal static class ArchiveFolder
{
    /// <summary>On a Mac beside the settings rather than the logs, as a person empties <c>~/Library/Logs</c> as logs.</summary>
    public static string Default { get; } =
        Path.Combine(OperatingSystem.IsMacOS() ? Path.GetDirectoryName(ConfigStore.DefaultPath)! : ThermiLog.Folder, "history");

    /// <summary>
    /// Makes <paramref name="folder"/>, or takes it as it is when it is the person's, and says whether thermi may write in
    /// it: never <paramref name="raised"/>, as an elevated process or root, never through a link, never into one another user made.
    /// </summary>
    public static bool Ready(string folder, bool raised)
    {
        if (raised)
        {
            return false;
        }

        try
        {
            if (File.Exists(folder) || (Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget is not null))
            {
                return false;
            }

            if (OperatingSystem.IsWindows())
            {
                MakeOnWindows(folder);
            }
            else
            {
                // Only the owner, or root, which never gets here, may change a folder's mode: setting it proves it is the person's.
                Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            return new DirectoryInfo(folder).LinkTarget is null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static UnixFileMode FileMode => UnixFileMode.UserRead | UnixFileMode.UserWrite;

    [SupportedOSPlatform("windows")]
    private static void MakeOnWindows(string folder)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var person = identity.User ?? throw new UnauthorizedAccessException("No user to own the history.");
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        IdentityReference[] owners =
        [
            person,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
        ];
        foreach (var who in owners)
        {
            rules.AddAccessRule(new FileSystemAccessRule(
                who,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        // A new folder is made with its rules, never for a moment with those its parent hands down; one there gets them again.
        var made = new DirectoryInfo(folder);
        if (made.Exists)
        {
            made.SetAccessControl(rules);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(made.FullName)!);
            made.Create(rules);
        }
    }
}
