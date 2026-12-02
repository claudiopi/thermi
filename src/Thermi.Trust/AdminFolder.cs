using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.Security.Authorization;
using Windows.Win32.Storage.FileSystem;

namespace Thermi.Trust;

/// <summary>
/// Folders only administrators, SYSTEM and Windows' installer may change, as thermi's own under Program Files, where a
/// process running as SYSTEM may keep what it runs. A folder a user could make first, as one in ProgramData, would let
/// them swap a link in between a check and a change made by its path, or leave a DLL the next program loads.
/// </summary>
public static class AdminFolder
{
    // Generic write and all, as a rule only children inherit may carry them, then mapped to each file's own rights.
    private const FileSystemRights Writes = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
        | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | (FileSystemRights)0x40000000 | (FileSystemRights)0x10000000;

    // Generic read, likewise.
    private const FileSystemRights Reads = FileSystemRights.ReadData | FileSystemRights.ReadExtendedAttributes
        | (FileSystemRights)unchecked((int)0x80000000);

    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier Installer = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    /// <summary>
    /// A new folder in <paramref name="parent"/>, named <paramref name="prefix"/> and a part nobody can guess, made with
    /// administrators' access from the start, and <paramref name="user"/>'s for a per-user install, failing rather than
    /// reusing one that is there: nobody else ever held it. Null when <paramref name="parent"/> is not one only they change;
    /// the parent is only read.
    /// </summary>
    public static string? Fresh(string parent, string prefix, SecurityIdentifier? user = null)
    {
        var fresh = Path.Combine(parent, prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
        return AdminsOnly(parent, user) && Make(fresh, everyoneReads: user is null, user) ? fresh : null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a real folder, owned by administrators, that nobody else may write to; with
    /// <paramref name="user"/>, a per-user install's, which that user may own and write too, since anyone who can write it
    /// already runs as them (docs/adr/0016-admin-on-demand.md). A rule only its children inherit is no access to it. Read
    /// only, and never throws.
    /// </summary>
    public static bool AdminsOnly(string path, SecurityIdentifier? user = null) => Holds(path, user, Writes, inherited: false);

    /// <summary>
    /// Whether <paramref name="path"/> passes <see cref="AdminsOnly"/> and nobody else may read it or what it holds either,
    /// as a folder of crash dumps, which hold a process's memory: a rule only its children inherit counts too, as one that
    /// grants changing a dump's rules would grant reading it. Read only, and never throws.
    /// </summary>
    public static bool AdminsAlone(string path, SecurityIdentifier? user = null) => Holds(path, user, Reads | Writes, inherited: true);

    /// <summary>
    /// Makes the folder <paramref name="path"/> with administrators' access from its first moment, every user's to read
    /// when <paramref name="everyoneReads"/>, else nobody else's, and <paramref name="user"/>'s for a per-user install;
    /// false when anything is there, which it never reuses.
    /// </summary>
    public static unsafe bool Make(string path, bool everyoneReads, SecurityIdentifier? user = null)
    {
        fixed (byte* descriptor = Protected(user, everyoneReads).GetSecurityDescriptorBinaryForm())
        {
            var attributes = new SECURITY_ATTRIBUTES { nLength = (uint)sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = descriptor };
            return PInvoke.CreateDirectory(path, attributes);
        }
    }

    // Whether the owner is trusted and no rule grants anyone else one of the refused rights; a rule only the children
    // inherit counts only where what they hold matters.
    private static bool Holds(string path, SecurityIdentifier? user, FileSystemRights refused, bool inherited)
    {
        // One handle, which follows no link, answers both what the entry is and its rules: asked by its name twice, a user
        // who owns it could swap in a junction between the two and have another folder's rules read.
        using var folder = PInvoke.CreateFile(
            path,
            (uint)(FILE_ACCESS_RIGHTS.READ_CONTROL | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES),
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT,
            null);
        if (folder.IsInvalid || !IsFolder(folder) || RulesOf(folder) is not { } now)
        {
            return false;
        }

        return Trusted(now.GetOwner(typeof(SecurityIdentifier)), user)
            && now.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .All(rule => rule.AccessControlType == AccessControlType.Deny
                    || (!inherited && rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
                    || ((int)rule.FileSystemRights & (int)refused) == 0
                    || Trusted(rule.IdentityReference, user));
    }

    private static bool IsFolder(SafeFileHandle entry)
    {
        if (!PInvoke.GetFileInformationByHandle(entry, out var info))
        {
            return false;
        }

        var attributes = (FileAttributes)info.dwFileAttributes;
        return attributes.HasFlag(FileAttributes.Directory) && !attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private static unsafe DirectorySecurity? RulesOf(SafeFileHandle entry)
    {
        const OBJECT_SECURITY_INFORMATION Asked = OBJECT_SECURITY_INFORMATION.OWNER_SECURITY_INFORMATION
            | OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION;
        if (PInvoke.GetSecurityInfo(entry, SE_OBJECT_TYPE.SE_FILE_OBJECT, Asked, out _, out _, out _, out _, out var descriptor)
            != WIN32_ERROR.ERROR_SUCCESS)
        {
            return null;
        }

        try
        {
            var security = new DirectorySecurity();
            security.SetSecurityDescriptorBinaryForm(
                new ReadOnlySpan<byte>(descriptor.Value, (int)PInvoke.GetSecurityDescriptorLength(descriptor)).ToArray());
            return security;
        }
        finally
        {
            PInvoke.LocalFree((HLOCAL)descriptor.Value);
        }
    }

    /// <summary>Whether <paramref name="who"/> is SYSTEM or the administrators, as owns what a service or an administrator made.</summary>
    public static bool IsAdministrator(IdentityReference? who) => who is SecurityIdentifier sid && (sid == System || sid == Administrators);

    /// <summary>
    /// A file's access for SYSTEM and administrators alone, and <paramref name="user"/> in a per-user install, which no other
    /// user can open, even to read, and so hold open.
    /// </summary>
    public static FileSecurity PrivateFile(SecurityIdentifier? user = null)
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, AccessControlType.Allow));
        if (user is not null)
        {
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        }

        return security;
    }

    // Program Files' own owner and writer is TrustedInstaller, which only Windows' servicing runs as.
    private static bool Trusted(IdentityReference? who, SecurityIdentifier? user) =>
        who is SecurityIdentifier sid && (sid == System || sid == Administrators || sid == Installer || sid == user);

    private static DirectorySecurity Protected(SecurityIdentifier? user, bool everyoneReads)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(
            new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
        if (user is not null)
        {
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
        }

        if (everyoneReads)
        {
            security.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, All, PropagationFlags.None, AccessControlType.Allow));
        }

        return security;
    }
}
