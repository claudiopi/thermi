using System.Runtime.InteropServices;

namespace Thermi.MacOS.Cli.Native;

/// <summary>
/// The login this process runs in, by the Security framework's <c>SessionGetInfo</c>, which .NET's bindings leave out and
/// <c>thermi-cli</c> has none of: sshd opens a session of its own for each login, marked remote and with no access to the
/// window server, and every process the login starts stays in it, whatever its environment, and as root after a
/// <c>sudo</c>. The person's own session, at the screen or through Screen Sharing, has the window server.
/// </summary>
internal static partial class Login
{
    private const string Library = "/System/Library/Frameworks/Security.framework/Security";

    // callerSecuritySession, the session of the process that asks.
    private const uint Caller = uint.MaxValue;

    private const uint HasGraphicAccess = 0x10;

    private const uint IsRemote = 0x1000;

    /// <summary>Whether this process runs in a login from another computer that has no screen here, as SSH's.</summary>
    public static bool Remote() => SessionGetInfo(Caller, out _, out var attributes) == 0 && (attributes & (IsRemote | HasGraphicAccess)) == IsRemote;

    [LibraryImport(Library, EntryPoint = "SessionGetInfo")]
    private static partial int SessionGetInfo(uint session, out uint id, out uint attributes);
}
