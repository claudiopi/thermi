using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Thermi.MacOS.Cli.Native;

internal enum PathKind
{
    Other,

    Folder,

    Socket,
}

/// <summary>A path's owner, its kind, its permissions and its group, a link's own where it is one.</summary>
internal sealed record PathStatus(uint Owner, PathKind Kind, UnixFileMode Mode, uint Group);

/// <summary>
/// Who owns a path and which file it is, by libSystem's <c>lstat</c>, which tells a link apart from where it leads, where
/// a path leads with every link followed, by <c>realpath</c>, and the program a process runs as the kernel names it, by
/// libproc's <c>proc_pidpath</c>: .NET tells none.
/// </summary>
internal static partial class Paths
{
    private const string Library = "/usr/lib/libSystem.B.dylib";

    // struct stat on Apple silicon, 144 bytes: st_dev, 32 bits, at 0, st_mode, 16 bits, at 4, st_ino, 64 bits, at 8, then
    // st_uid and st_gid, 32 bits each, at 16 and 20.
    private const int StatSize = 144;
    private const int DeviceAt = 0;
    private const int ModeAt = 4;
    private const int NodeAt = 8;
    private const int OwnerAt = 16;
    private const int GroupAt = 20;

    // st_mode's kind of file, S_IFMT, and two of its kinds, S_IFDIR and S_IFSOCK; its permissions are UnixFileMode's bits.
    private const int KindBits = 0xF000;
    private const int FolderKind = 0x4000;
    private const int SocketKind = 0xC000;
    private const int PermissionBits = 0xFFF;

    // PATH_MAX, the most realpath writes, and libproc's PROC_PIDPATHINFO_MAXSIZE.
    private const int Longest = 1024;
    private const int LongestProgram = 4 * Longest;

    /// <summary>What is at <paramref name="path"/> itself, or null where nothing is.</summary>
    public static unsafe PathStatus? Status(string path)
    {
        var stat = stackalloc byte[StatSize];
        if (LinkStatus(path, stat) != 0)
        {
            return null;
        }

        var fields = new ReadOnlySpan<byte>(stat, StatSize);
        var mode = BinaryPrimitives.ReadUInt16LittleEndian(fields[ModeAt..]);
        var kind = (mode & KindBits) switch
        {
            FolderKind => PathKind.Folder,
            SocketKind => PathKind.Socket,
            _ => PathKind.Other,
        };
        var owner = BinaryPrimitives.ReadUInt32LittleEndian(fields[OwnerAt..]);
        return new PathStatus(owner, kind, (UnixFileMode)(mode & PermissionBits), BinaryPrimitives.ReadUInt32LittleEndian(fields[GroupAt..]));
    }

    /// <summary>
    /// Which file is at <paramref name="path"/> itself, by its volume and its inode, which a rename keeps and a file written
    /// anew never shares, or null where nothing is.
    /// </summary>
    public static unsafe (int Device, ulong Node)? Identity(string path)
    {
        var stat = stackalloc byte[StatSize];
        if (LinkStatus(path, stat) != 0)
        {
            return null;
        }

        var fields = new ReadOnlySpan<byte>(stat, StatSize);
        return (BinaryPrimitives.ReadInt32LittleEndian(fields[DeviceAt..]), BinaryPrimitives.ReadUInt64LittleEndian(fields[NodeAt..]));
    }

    /// <summary>Where <paramref name="path"/> leads, with every link on its way followed, or null where any of it is missing.</summary>
    public static unsafe string? Real(string path)
    {
        var resolved = stackalloc byte[Longest];
        return RealPath(path, resolved) is null ? null : Marshal.PtrToStringUTF8((nint)resolved);
    }

    /// <summary>The program process <paramref name="id"/> runs, with every link followed, or null for one gone.</summary>
    public static unsafe string? ProgramOf(int id)
    {
        var buffer = stackalloc byte[LongestProgram];
        var length = ProcessPath(id, buffer, LongestProgram);
        return length > 0 ? Real(Encoding.UTF8.GetString(buffer, length)) : null;
    }

    [LibraryImport(Library, EntryPoint = "lstat", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int LinkStatus(string path, byte* stat);

    [LibraryImport(Library, EntryPoint = "realpath", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial byte* RealPath(string path, byte* resolved);

    [LibraryImport(Library, EntryPoint = "proc_pidpath")]
    private static unsafe partial int ProcessPath(int id, byte* buffer, uint size);
}
