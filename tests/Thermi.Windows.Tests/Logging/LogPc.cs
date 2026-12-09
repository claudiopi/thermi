extern alias sensors;

using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Service;
using sensors::Thermi.Sensors.Windows.Updates;
using Thermi.Windows.Tests.Processes;
using Thermi.Windows.Tests.Updates;

namespace Thermi.Windows.Tests.Logging;

/// <summary>
/// A PC's <c>%ProgramData%\thermi</c> as <c>thermi-sensors</c> sets it up and logs in it, in a folder of the test's own:
/// its folders checked and made by the real rules, with the test's user standing for the administrators, as the tests run
/// without admin rights; Windows' dump keys and its event log faked; and the user's own log folder beside it.
/// </summary>
internal sealed class LogPc : IDisposable
{
    public static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!;

    /// <summary>A <c>%ProgramData%\thermi</c> that is never there and is never made, for a host that logs to no PC's.</summary>
    public static MachineSetup Nowhere { get; } =
        new(Path.Combine(AppContext.BaseDirectory, "no-machine", "thermi"), new FolderAccess(_ => false, (_, _) => null, () => null), new FakeSystem());

    /// <summary>A PC with <c>%ProgramData%</c> and nothing of thermi's in it.</summary>
    public LogPc()
    {
        Directory.CreateDirectory(Parent);
    }

    public string Parent { get; } = Path.Combine(AppContext.BaseDirectory, "log-pcs", Guid.NewGuid().ToString("N"));

    public string Root => Path.Combine(Parent, "thermi");

    public string Logs => Path.Combine(Root, "logs");

    public string Dumps => Path.Combine(Root, "dumps");

    public string UserLog => Path.Combine(Parent, "user", "thermi-sensors.log");

    public FakeSystem System { get; init; } = new();

    public ListLogger Events { get; } = new();

    public StringWriter Error { get; } = new();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

    /// <summary>How the folders are checked and made: by the real rules, the test's user trusted as an administrator is.</summary>
    public FolderAccess Access { get; set; } = FolderAccess.ForUser(Me);

    public string Install => Path.Combine(Logs, "thermi-install.log");

    /// <summary>The host's environment on this PC, whose sensors fail to open with <paramref name="failure"/>, or never open.</summary>
    public SensorHostEnvironment Environment(Exception? failure = null) =>
        new((_, _, _, _) => throw failure ?? new InvalidOperationException("No test opens the sensors here."), Clock, TextWriter.Null, Error, Events)
        {
            Machine = new MachineSetup(Root, Access, System),
            Raised = true,
            UserLog = UserLog,
            PipeName = "thermi-log-pc-" + Guid.NewGuid().ToString("N"),
        };

    /// <summary>
    /// Adds a rule granting every user <paramref name="rights"/>, as a person or a program may have added since, on what the
    /// folder holds alone when <paramref name="childrenOnly"/>.
    /// </summary>
    public static void Grant(string folder, FileSystemRights rights, bool childrenOnly = false)
    {
        var info = new DirectoryInfo(folder);
        var security = info.GetAccessControl();
        const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            rights,
            All,
            childrenOnly ? PropagationFlags.InheritOnly : PropagationFlags.None,
            AccessControlType.Allow));
        info.SetAccessControl(security);
    }

    /// <summary>
    /// Adds a rule, on what the folder holds alone, granting every user generic write, as a program may write one and as
    /// <see cref="FileSystemAccessRule"/> cannot.
    /// </summary>
    public static void GrantGenericWrite(string folder)
    {
        const int GenericWrite = 0x40000000;
        var info = new DirectoryInfo(folder);
        var raw = new RawSecurityDescriptor(info.GetAccessControl().GetSecurityDescriptorBinaryForm(), 0);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        const AceFlags ChildrenOnly = AceFlags.ObjectInherit | AceFlags.ContainerInherit | AceFlags.InheritOnly;
        raw.DiscretionaryAcl!.InsertAce(raw.DiscretionaryAcl.Count, new CommonAce(ChildrenOnly, AceQualifier.AccessAllowed, GenericWrite, users, false, null));
        var bytes = new byte[raw.BinaryLength];
        raw.GetBinaryForm(bytes, 0);
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorBinaryForm(bytes, AccessControlSections.Access);
        info.SetAccessControl(security);
    }

    /// <summary>A junction at <paramref name="link"/> to <paramref name="target"/>, as any user can make one.</summary>
    public static async Task LinkAsync(string link, string target)
    {
        var (code, said) = await DesktopProcess.RunAsync("cmd", ["/c", "mklink", "/J", link, target], TimeSpan.FromMinutes(1));
        Assert.True(code == 0, said);
    }

    /// <summary>A log's text as the report reads it: beside the process that keeps it open for writing.</summary>
    public static string Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    /// <summary>Every log under the PC, by its path from it.</summary>
    public IReadOnlyList<string> Files() =>
    [
        .. Directory.EnumerateFiles(Parent, "*.log", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Parent, file))
            .Order(StringComparer.Ordinal),
    ];

    public void Dispose()
    {
        // A recursive delete refuses a junction, so the links go first, on their own.
        foreach (var link in Directory.GetDirectories(Parent, "*", SearchOption.AllDirectories)
            .Where(folder => File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)))
        {
            Directory.Delete(link);
        }

        Directory.Delete(Parent, recursive: true);
    }
}
