using System.Security.AccessControl;
using System.Security.Principal;
using Thermi.Trust;

namespace Thermi.Sensors.Windows.Updates;

/// <summary>
/// How the updater and the logs' setup tell a folder only its owners change, or only they read, make a new one that is
/// from the start, at a name nobody could guess or at one they name, and make a file no user may open; a test's, which
/// runs without admin rights, makes its files as the folder's.
/// </summary>
internal sealed record FolderAccess(Func<string, bool> AdminsOnly, Func<string, string, string?> Fresh, Func<FileSecurity?> Private)
{
    public static FolderAccess Admins { get; } =
        new(path => AdminFolder.AdminsOnly(path), (parent, prefix) => AdminFolder.Fresh(parent, prefix), () => AdminFolder.PrivateFile())
        {
            AdminsAlone = path => AdminFolder.AdminsAlone(path),
            Make = (path, everyoneReads) => AdminFolder.Make(path, everyoneReads),
        };

    /// <summary>Whether nobody but the owners may read the folder or what it holds either.</summary>
    public Func<string, bool> AdminsAlone { get; init; } = _ => false;

    /// <summary>Makes the folder at a path, every user's to read or nobody else's; false when anything is there.</summary>
    public Func<string, bool, bool> Make { get; init; } = (_, _) => false;

    /// <summary>A per-user install's: only <paramref name="user"/>, SYSTEM and administrators write it (docs/adr/0016-admin-on-demand.md).</summary>
    public static FolderAccess ForUser(SecurityIdentifier user) =>
        new(path => AdminFolder.AdminsOnly(path, user), (parent, prefix) => AdminFolder.Fresh(parent, prefix, user), () => AdminFolder.PrivateFile(user))
        {
            AdminsAlone = path => AdminFolder.AdminsAlone(path, user),
            Make = (path, everyoneReads) => AdminFolder.Make(path, everyoneReads, user),
        };
}
