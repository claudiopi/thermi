using System.Security.AccessControl;
using System.Security.Principal;
using Thermi.App.Archive;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// The history's folder on Windows (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): what a backup or another
/// user of the PC could read of it.
/// </summary>
public sealed class ArchiveWindowsTests : IDisposable
{
    private readonly string _local = Path.Combine(AppContext.BaseDirectory, "archives", Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_local, recursive: true);

    [Fact]
    public void TheWindowsArchiveIsThePersonsAlone()
    {
        // A LOCALAPPDATA every user of the PC may read, as a profile moved by hand or a tool's copy can leave it.
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var open = new DirectorySecurity();
        var inherited = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        open.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.ReadAndExecute, inherited, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(_local).SetAccessControl(open);
        var folder = Path.Combine(_local, "thermi", "history");

        Assert.True(ArchiveFolder.Ready(folder, raised: false));
        Assert.False(ArchiveFolder.Ready(Path.Combine(_local, "raised"), raised: true));

        var rules = new DirectoryInfo(folder).GetAccessControl();
        var granted = rules.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Where(rule => rule.AccessControlType == AccessControlType.Allow)
            .Select(rule => rule.IdentityReference.Value).ToHashSet();
        string[] owners =
        [
            WindowsIdentity.GetCurrent().User!.Value,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value,
        ];
        Assert.True(rules.AreAccessRulesProtected);
        Assert.Equal(owners.Order(), granted.Order());
        Assert.False(Directory.Exists(Path.Combine(_local, "raised")));
    }
}
