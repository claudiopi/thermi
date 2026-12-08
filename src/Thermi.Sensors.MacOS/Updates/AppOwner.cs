using System.Runtime.InteropServices;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// Whether the person may replace thermi's app, which the service updates (docs/adr/0036-mac-updates-that-go-back.md) and
/// About tells: only its owner, who may write it and the folder it is in, so two accounts that may both write Applications
/// never swap it at once, nor delete each other's stage. <c>access</c>, from libSystem, answers with the permissions and
/// ACLs, which .NET does not read.
/// </summary>
internal static partial class AppOwner
{
    private const string Library = "/usr/lib/libSystem.B.dylib";

    private const int WriteOk = 0x2;

    public static bool MayReplace(string app) => Refusal(app) is null;

    /// <summary>
    /// Why the person may not replace <paramref name="app"/>, or null: a folder they may not write, as Applications is to a
    /// standard account, is said apart from an app another account owns, as the fix for each is another.
    /// </summary>
    public static string? Refusal(string app)
    {
        var folder = Path.GetDirectoryName(app)!;
        return !Writable(folder) ? $"{folder} is not this account's to write, as when it is a standard account and not an administrator"
            : !Writable(app) || !Owned(app) ? $"{app} is not the person's to replace, as when another account installed it"
            : null;
    }

    private static bool Writable(string path) => Access(path, WriteOk) == 0;

    // Only a file's owner, or root, may change its mode, which this sets to what it is, changing nothing.
    private static bool Owned(string path)
    {
        try
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path));
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    [LibraryImport(Library, EntryPoint = "access", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Access(string path, int mode);
}
