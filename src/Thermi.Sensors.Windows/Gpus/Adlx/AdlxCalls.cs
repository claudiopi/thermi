using System.Runtime.InteropServices;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>
/// ADLX's interfaces as the C sections of its SDK's headers lay them out (<c>SDK/Include</c>, MIT): each a pointer to a
/// table of function pointers, its slots in the order its <c>Vtbl</c> struct declares them, which ADLX promises never
/// change. The slots ADR 0047 names are here, with each interface's <c>Release</c> and <c>QueryInterface</c> and the lists'
/// <c>Size</c> and <c>At</c>; and beyond them, those a curve needs to be written, the empty states list and each state's
/// get and set of its temperature and speed, and the automatic tuning's, which <see cref="IAdlxCard.AutoTuning"/> reads
/// so the person is told before a reset to factory undoes it.
/// </summary>
internal static unsafe class AdlxCalls
{
    // IADLXInterface (ADLXDefines.h): Acquire, Release, QueryInterface, first in every interface but IADLXSystem.
    public const int Release = 1;
    public const int QueryInterface = 2;

    // IADLXSystem (ISystem.h), which ADLX keeps, with no Acquire or Release.
    public const int GetGpus = 1;
    public const int GetGpuTuningServices = 8;

    // IADLXList (ICollections.h), which IADLXGPUList and IADLXManualFanTuningStateList extend, and their own typed At.
    public const int Size = 3;
    public const int TypedAt = 11;

    // IADLXGPU (ISystem.h).
    public const int PnpString = 9;

    // IADLXGPUTuningServices (IGPUTuning.h).
    public const int ResetToFactory = 5;
    public const int IsSupportedAutoTuning = 6;
    public const int IsSupportedManualFanTuning = 10;
    public const int GetAutoTuning = 12;
    public const int GetManualFanTuning = 16;

    // IADLXGPUAutoTuning (IGPUAutoTuning.h).
    public const int IsCurrentUndervoltGpu = 6;
    public const int IsCurrentOverclockGpu = 7;
    public const int IsCurrentOverclockVram = 8;

    // IADLXManualFanTuning1 (IGPUManualFanTuning.h), whose first slots are IADLXManualFanTuning's.
    public const int GetFanTuningRanges = 3;
    public const int GetFanTuningStates = 4;
    public const int GetEmptyFanTuningStates = 5;
    public const int IsValidFanTuningStates = 6;
    public const int SetFanTuningStates = 7;
    public const int IsSupportedZeroRpm = 8;
    public const int GetZeroRpmState = 9;
    public const int SetZeroRpmState = 10;
    public const int GetDefaultFanTuningStates = 23;
    public const int GetDefaultZeroRpmState = 27;

    // IADLXManualFanTuningState (IGPUManualFanTuning.h).
    public const int GetFanSpeed = 3;
    public const int SetFanSpeed = 4;
    public const int GetTemperature = 5;
    public const int SetTemperature = 6;

    // ADLX_RESULT (ADLXDefines.h): ADLX_SUCCEEDED's three codes, and the two the seam tells apart.
    private const int AlreadyInitialized = 2;
    private const int OrphanObjects = 11;
    private const int ResetNeeded = 18;

    /// <summary>What ADLX answered, as the seam tells it: <c>ADLX_SUCCEEDED</c>'s codes are all a success.</summary>
    public static AdlxResult Result(int code) => code switch
    {
        >= 0 and <= AlreadyInitialized => AdlxResult.Ok,
        OrphanObjects => AdlxResult.Orphan,
        ResetNeeded => AdlxResult.ResetNeeded,
        _ => AdlxResult.Failed,
    };

    /// <summary>Releases an object, unless the call that last reached it answered an orphan's result: its memory is no longer ADLX's.</summary>
    public static void Drop(nint self, AdlxResult result)
    {
        if (result != AdlxResult.Orphan)
        {
            Drop(self);
        }
    }

    public static void Drop(nint self)
    {
        if (self != 0)
        {
            _ = ((delegate* unmanaged[Stdcall]<nint, int>)Slot(self, Release))(self);
        }
    }

    /// <summary>The interface <paramref name="self"/> also is, by the name its header declares with <c>ADLX_DECLARE_IID</c>.</summary>
    public static AdlxResult Query(nint self, string id, out nint found)
    {
        nint got = 0;
        fixed (char* name = id)
        {
            var code = ((delegate* unmanaged[Stdcall]<nint, char*, nint*, int>)Slot(self, QueryInterface))(self, name, &got);
            found = got;
            return Result(code);
        }
    }

    /// <summary>An interface a slot hands out, which the caller releases: <c>(pThis, IADLX**)</c>.</summary>
    public static AdlxResult Get(nint self, int slot, out nint got)
    {
        nint item = 0;
        var code = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(self, slot))(self, &item);
        got = item;
        return Result(code);
    }

    /// <summary>An interface a service's slot hands out for a GPU: <c>(pThis, IADLXGPU*, IADLX**)</c>.</summary>
    public static AdlxResult Get(nint self, int slot, nint gpu, out nint got)
    {
        nint item = 0;
        var code = ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(self, slot))(self, gpu, &item);
        got = item;
        return Result(code);
    }

    /// <summary>An <c>adlx_bool</c> a slot answers: <c>(pThis, adlx_bool*)</c>.</summary>
    public static AdlxResult Flag(nint self, int slot, out bool value)
    {
        var flag = stackalloc byte[1];
        flag[0] = 0;
        var code = ((delegate* unmanaged[Stdcall]<nint, byte*, int>)Slot(self, slot))(self, flag);
        value = flag[0] != 0;
        return Result(code);
    }

    /// <summary>An <c>adlx_bool</c> a service's slot answers for a GPU: <c>(pThis, IADLXGPU*, adlx_bool*)</c>.</summary>
    public static AdlxResult Flag(nint self, int slot, nint gpu, out bool value)
    {
        var flag = stackalloc byte[1];
        flag[0] = 0;
        var code = ((delegate* unmanaged[Stdcall]<nint, nint, byte*, int>)Slot(self, slot))(self, gpu, flag);
        value = flag[0] != 0;
        return Result(code);
    }

    public static AdlxResult SetFlag(nint self, int slot, bool value) =>
        Result(((delegate* unmanaged[Stdcall]<nint, byte, int>)Slot(self, slot))(self, value ? (byte)1 : (byte)0));

    /// <summary>An <c>adlx_int</c> a slot answers: <c>(pThis, adlx_int*)</c>.</summary>
    public static AdlxResult Number(nint self, int slot, out int value)
    {
        var number = 0;
        var code = ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(self, slot))(self, &number);
        value = number;
        return Result(code);
    }

    public static AdlxResult SetNumber(nint self, int slot, int value) =>
        Result(((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(self, slot))(self, value));

    /// <summary>A zero-terminated string a slot answers, which ADLX keeps: <c>(pThis, const char**)</c>.</summary>
    public static AdlxResult Text(nint self, int slot, out string value)
    {
        var text = stackalloc nint[1];
        text[0] = 0;
        var code = ((delegate* unmanaged[Stdcall]<nint, byte**, int>)Slot(self, slot))(self, (byte**)text);
        value = text[0] == 0 ? "" : Marshal.PtrToStringUTF8(text[0]) ?? "";
        return Result(code);
    }

    /// <summary>The count of a list's items: an <c>adlx_uint</c>, not a result.</summary>
    public static int Count(nint list) => (int)((delegate* unmanaged[Stdcall]<nint, uint>)Slot(list, Size))(list);

    /// <summary>A list's item, which the caller releases.</summary>
    public static AdlxResult At(nint list, int index, out nint item)
    {
        nint got = 0;
        var code = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(list, TypedAt))(list, (uint)index, &got);
        item = got;
        return Result(code);
    }

    /// <summary>
    /// A GPU's fan speed and temperature ranges: two <c>ADLX_IntRange</c>s (ADLXStructures.h), each a minimum, a maximum
    /// and a step, three <c>adlx_int</c>s.
    /// </summary>
    public static AdlxResult Ranges(nint fan, out CardRanges speeds)
    {
        int* speed = stackalloc int[3];
        int* temperature = stackalloc int[3];
        var code = ((delegate* unmanaged[Stdcall]<nint, int*, int*, int>)Slot(fan, GetFanTuningRanges))(fan, speed, temperature);
        speeds = new CardRanges(speed[0], speed[1]);
        return Result(code);
    }

    public static AdlxResult IsValid(nint fan, nint states, out int invalid)
    {
        var index = -1;
        var code = ((delegate* unmanaged[Stdcall]<nint, nint, int*, int>)Slot(fan, IsValidFanTuningStates))(fan, states, &index);
        invalid = index;
        return Result(code);
    }

    /// <summary>A call of an interface's slot on a GPU or a list: <c>(pThis, IADLX*)</c>.</summary>
    public static AdlxResult With(nint self, int slot, nint other) =>
        Result(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(self, slot))(self, other));

    private static void* Slot(nint self, int slot) => (*(void***)self)[slot];
}
