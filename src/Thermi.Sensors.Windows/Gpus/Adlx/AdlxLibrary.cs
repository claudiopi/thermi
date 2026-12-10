using System.Globalization;
using System.Runtime.InteropServices;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>The three exports of <c>amdadlx64.dll</c> the binding calls, as ADLX.h names them.</summary>
internal readonly record struct AdlxExports(nint QueryVersion, nint Initialize, nint Terminate);

/// <summary>
/// AMD's driver's <c>amdadlx64.dll</c> (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), loaded from System32 alone, as
/// every vendor's library is (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md), and its exports called.
/// </summary>
internal static unsafe class AdlxLibrary
{
    /// <summary>ADLX 1.4 as ADLXDefines.h's <c>ADLX_MAKE_FULL_VER</c> makes it: the first with the card's default fan states.</summary>
    public const ulong Version14 = (1UL << 48) | (4UL << 32);

    private const string Library = "amdadlx64.dll";

    /// <summary>The exports, or null where AMD's driver put no ADLX in System32, or one that lacks any of them.</summary>
    public static AdlxExports? Load()
    {
        if (!NativeLibrary.TryLoad(Library, typeof(AdlxLibrary).Assembly, DllImportSearchPath.System32, out var library))
        {
            return null;
        }

        return NativeLibrary.TryGetExport(library, "ADLXQueryVersion", out var version)
            && NativeLibrary.TryGetExport(library, "ADLXInitialize", out var initialize)
            && NativeLibrary.TryGetExport(library, "ADLXTerminate", out var terminate)
            ? new AdlxExports(version, initialize, terminate)
            : null;
    }

    /// <summary>The driver's ADLX version, as <c>ADLXQueryVersion</c> says it, "1.4" on; null where it says none.</summary>
    public static Version? QueryVersion(AdlxExports exports)
    {
        var text = stackalloc nint[1];
        text[0] = 0;
        if (AdlxCalls.Result(((delegate* unmanaged[Cdecl]<byte**, int>)exports.QueryVersion)((byte**)text)) != AdlxResult.Ok || text[0] == 0)
        {
            return null;
        }

        // Its major and minor numbers, whatever follows them.
        var parts = (Marshal.PtrToStringUTF8(text[0]) ?? "").Split('.');
        return parts.Length >= 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(string.Concat(parts[1].TakeWhile(char.IsAsciiDigit)), NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            ? new Version(major, minor)
            : null;
    }

    /// <summary>Starts ADLX for version 1.4's interfaces, which later versions keep: its system, or the result it failed with.</summary>
    public static int Initialize(AdlxExports exports, out nint system)
    {
        nint started = 0;
        var code = ((delegate* unmanaged[Cdecl]<ulong, nint*, int>)exports.Initialize)(Version14, &started);
        system = started;
        return code;
    }

    public static void Terminate(AdlxExports exports) => _ = ((delegate* unmanaged[Cdecl]<int>)exports.Terminate)();
}
