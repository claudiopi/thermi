using System.Runtime.InteropServices;

namespace Thermi.Linux;

/// <summary>
/// glibc's malloc gives threads arenas of their own, up to eight a core, and each keeps what it freed: a 24-core PC's
/// overlay held 25 MB more in them within an hour. Its units set MALLOC_ARENA_MAX=2 before .NET starts; an overlay started
/// otherwise, from the launcher after "Exit thermi" or with --trace, caps them here, before its own threads start. The
/// settings window, a process of thermi's too, is held to the same.
/// </summary>
internal static partial class MallocArenas
{
    // glibc's M_ARENA_MAX.
    private const int ArenaMax = -8;

    public static void Cap() => _ = SetOption(ArenaMax, 2);

    [LibraryImport("libc", EntryPoint = "mallopt")]
    private static partial int SetOption(int option, int value);
}
