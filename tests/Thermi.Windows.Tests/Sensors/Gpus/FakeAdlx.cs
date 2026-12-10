extern alias sensors;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using sensors::Thermi.Sensors.Windows.Gpus.Adlx;
using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;

namespace Thermi.Windows.Tests.Sensors.Gpus;

/// <summary>
/// AMD's ADLX as its C headers lay out its tables, in unmanaged memory, with two GPUs and one card's fan: each slot the
/// binding may call answers as the driver's would, and any other slot, or any call on what ADLX orphaned, counts as wrong.
/// Each object counts the holds it handed out, so a test sees what the binding never released.
/// </summary>
internal sealed unsafe class FakeAdlx : IDisposable
{
    public const string Matched = @"PCI\VEN_1002&DEV_744C&SUBSYS_0E3B1002&REV_C8\6&2A7A1F5&0&00000019";

    private const int Slots = 28;
    private const int AdlxFail = 3;
    private const int UnknownInterface = 6;

    private static FakeAdlx _current = null!;

    private readonly List<Item> _items = [];
    private readonly List<nint> _memory = [];
    private readonly Dictionary<string, nint> _strings = [];
    private Item _system = null!, _services = null!, _fan = null!, _auto = null!;
    private Item[] _gpus = [];

    public FakeAdlx(string version)
    {
        (_current, Version) = (this, version);
        Exports = new AdlxExports(
            (nint)(delegate* unmanaged[Cdecl]<byte**, int>)&QueryVersion,
            (nint)(delegate* unmanaged[Cdecl]<ulong, nint*, int>)&Initialize,
            (nint)(delegate* unmanaged[Cdecl]<int>)&Terminate);
    }

    /// <summary>The person's own curve in AMD Software, which the card holds at first.</summary>
    public static CardFans Person { get; } = Fans(zeroRpm: true, (30, 25), (50, 35), (65, 50), (80, 75), (95, 100));

    public static CardFans Defaults { get; } = Fans(zeroRpm: true, (40, 20), (55, 30), (70, 45), (85, 70), (95, 90));

    public AdlxExports Exports { get; }

    public string Version { get; set; }

    public ulong Asked { get; private set; }

    public int Started { get; private set; }

    public int Terminated { get; private set; }

    public int Resets { get; private set; }

    public int Wrong { get; private set; }

    public bool AutoTuned { get; set; }

    /// <summary>What the next write of the fan's states answers: one of ADLX_RESULT's codes.</summary>
    public int Answer { get; set; }

    public int Held => _items.Sum(item => item.Holds);

    public static CardFans Fans(bool zeroRpm, params (double Temperature, double Duty)[] points) =>
        new([.. points.Select(point => new CurvePoint(point.Temperature, point.Duty))], zeroRpm);

    public void Dispose()
    {
        foreach (var block in _memory)
        {
            NativeMemory.Free((void*)block);
        }

        foreach (var text in _strings.Values)
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    private static Item Of(nint self) => _current._items[((int*)self)[2]];

    private static bool Alive(nint self, out Item item)
    {
        item = Of(self);
        _current.Wrong += item.Dead ? 1 : 0;
        return !item.Dead;
    }

    // An answer through an out parameter, as an adlx_bool or an adlx_int.
    private static int Told<T>(nint self, T* to, Func<Item, T> value)
        where T : unmanaged
    {
        var alive = Alive(self, out var item);
        *to = alive ? value(item) : default;
        return alive ? 0 : AdlxFail;
    }

    private static int Told(nint self, byte* to, Func<Item, bool> value) => Told(self, to, item => value(item) ? (byte)1 : (byte)0);

    private static int Hand(Item item, nint* to)
    {
        item.Holds++;
        *to = item.Pointer;
        return 0;
    }

    // ADLX.h's exports, and every table's IADLXInterface slots: Acquire, Release and QueryInterface.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int QueryVersion(byte** version)
    {
        *version = (byte*)_current.Text(_current.Version);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Initialize(ulong version, nint* system)
    {
        (_current.Asked, _current.Started) = (version, _current.Started + 1);
        _current.Build();
        *system = _current._system.Pointer;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Terminate()
    {
        _current.Terminated++;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Acquire(nint self) => Alive(self, out var item) ? ++item.Holds : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Release(nint self) => Alive(self, out var item) ? --item.Holds : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Query(nint self, char* id, nint* to) =>
        !Alive(self, out var item) ? AdlxFail : new string(id) == item.Id ? Hand(item, to) : UnknownInterface;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int WrongSlot(nint self)
    {
        _current.Wrong++;
        return AdlxFail;
    }

    // ISystem.h: IADLXSystem's GetGPUs and GetGPUTuningServices, IADLXGPUList's Size and At_GPUList, IADLXGPU's PNPString.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Gpus(nint self, nint* list) => Alive(self, out _) ? Hand(_current.List(_current._gpus), list) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Services(nint self, nint* services) => Alive(self, out _) ? Hand(_current._services, services) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Size(nint self) => Alive(self, out var list) ? (uint)list.Children.Count : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int At(nint self, uint index, nint* item) => Alive(self, out var list) ? Hand(list.Children[(int)index], item) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Pnp(nint self, byte** pnp)
    {
        *pnp = Alive(self, out var gpu) ? (byte*)_current.Text(gpu.Id) : null;
        return gpu.Dead ? AdlxFail : 0;
    }

    // IGPUTuning.h's IADLXGPUTuningServices, and IGPUAutoTuning.h's IADLXGPUAutoTuning.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ResetToFactory(nint self, nint gpu)
    {
        _current.Resets += Alive(self, out _) && Of(gpu).Id == Matched ? 1 : 0;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Supported(nint self, nint gpu, byte* supported) => Told(self, supported, _ => true);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Yes(nint self, byte* supported) => Told(self, supported, _ => true);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int AutoTuning(nint self, nint gpu, nint* tuning) => Alive(self, out _) ? Hand(_current._auto, tuning) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FanTuning(nint self, nint gpu, nint* tuning) => Alive(self, out _) ? Hand(_current._fan, tuning) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Off(nint self, byte* current) => Told(self, current, _ => false);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Overclocked(nint self, byte* current) => Told(self, current, _ => _current.AutoTuned);

    // IGPUManualFanTuning.h's IADLXManualFanTuning1, its IADLXManualFanTuningStateList and IADLXManualFanTuningState.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Ranges(nint self, int* speed, int* temperature)
    {
        (speed[0], speed[1], speed[2], temperature[0], temperature[1], temperature[2]) = (20, 100, 1, 25, 100, 1);
        return Alive(self, out _) ? 0 : AdlxFail;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int States(nint self, nint* list) => Alive(self, out var fan) ? _current.Handed(fan.Curve, list) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Empty(nint self, nint* list) => Alive(self, out _) ? _current.Handed([(0, 0), (0, 0), (0, 0), (0, 0), (0, 0)], list) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DefaultStates(nint self, nint* list) => Alive(self, out _) ? _current.Handed(Points(Defaults), list) : AdlxFail;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int IsValid(nint self, nint list, int* error)
    {
        *error = Of(list).Children.FindIndex(state => state.Point.Speed is < 20 or > 100);
        return Alive(self, out _) ? 0 : AdlxFail;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Set(nint self, nint list)
    {
        var (answer, fake) = (_current.Answer, _current);
        fake.Answer = 0;
        if (!Alive(self, out var fan) || answer != 0)
        {
            fake.Orphan(answer);
            return answer == 0 ? AdlxFail : answer;
        }

        fan.Curve = [.. Of(list).Children.Select(state => state.Point)];
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Zero(nint self, byte* set) => Told(self, set, fan => fan.ZeroRpm);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetZeroRpm(nint self, byte set)
    {
        var alive = Alive(self, out var fan);
        fan.ZeroRpm = alive ? set != 0 : fan.ZeroRpm;
        return alive ? 0 : AdlxFail;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Speed(nint self, int* value) => Told(self, value, state => state.Point.Speed);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetSpeed(nint self, int value)
    {
        var alive = Alive(self, out var state);
        state.Point = alive ? state.Point with { Speed = value } : state.Point;
        return alive ? 0 : AdlxFail;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Temperature(nint self, int* value) => Told(self, value, state => state.Point.Temperature);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetTemperature(nint self, int value)
    {
        var alive = Alive(self, out var state);
        state.Point = alive ? state.Point with { Temperature = value } : state.Point;
        return alive ? 0 : AdlxFail;
    }

    private static (int Temperature, int Speed)[] Points(CardFans fans) =>
        [.. fans.Curve.Select(point => ((int)point.Temperature, (int)point.Duty))];

    // An orphan answer orphans every object, which no call may reach again, its holds gone with it.
    private void Orphan(int answer)
    {
        foreach (var item in _items.Where(_ => answer == 11))
        {
            (item.Dead, item.Holds) = (true, 0);
        }
    }

    private void Build()
    {
        _system = Make(null,
            (1, (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&Gpus), (8, (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&Services));
        _services = Make("IADLXGPUTuningServices",
            (5, (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&ResetToFactory),
            (6, (nint)(delegate* unmanaged[Stdcall]<nint, nint, byte*, int>)&Supported),
            (10, (nint)(delegate* unmanaged[Stdcall]<nint, nint, byte*, int>)&Supported),
            (12, (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)&AutoTuning),
            (16, (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)&FanTuning));
        _auto = Make("IADLXGPUAutoTuning",
            (6, (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int>)&Off),
            (7, (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int>)&Overclocked),
            (8, (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int>)&Off));
        _fan = Make("IADLXManualFanTuning1",
            (3, (nint)(delegate* unmanaged[Stdcall]<nint, int*, int*, int>)&Ranges),
            (4, (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&States),
            (5, (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&Empty),
            (6, (nint)(delegate* unmanaged[Stdcall]<nint, nint, int*, int>)&IsValid),
            (7, (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&Set),
            (8, (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int>)&Yes),
            (9, (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int>)&Zero),
            (10, (nint)(delegate* unmanaged[Stdcall]<nint, byte, int>)&SetZeroRpm),
            (23, (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&DefaultStates),
            (27, (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int>)&Yes));
        (_fan.Curve, _fan.ZeroRpm) = (Points(Person), true);
        _gpus = [Gpu(@"PCI\VEN_1002&DEV_73BF&SUBSYS_0E3A1002&REV_C1\6&1B2C3D4&0&00000008"), Gpu(Matched)];
    }

    private Item Gpu(string pnp) => Make(pnp, (9, (nint)(delegate* unmanaged[Stdcall]<nint, byte**, int>)&Pnp));

    private Item List(IEnumerable<Item> children)
    {
        var list = Make("IADLXList", (3, (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Size),
            (11, (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)&At));
        list.Children.AddRange(children);
        return list;
    }

    private int Handed((int Temperature, int Speed)[] points, nint* to)
    {
        var states = points.Select(point =>
        {
            var state = Make("IADLXManualFanTuningState",
                (3, (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&Speed),
                (4, (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&SetSpeed),
                (5, (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&Temperature),
                (6, (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&SetTemperature));
            state.Point = point;
            return state;
        });
        return Hand(List(states), to);
    }

    // An object's memory: its table, then its index among the items, as the system's has no IADLXInterface slots.
    private Item Make(string? id, params (int Slot, nint Call)[] calls)
    {
        var table = (nint*)NativeMemory.Alloc(Slots, (nuint)sizeof(nint));
        var self = (nint*)NativeMemory.Alloc(2, (nuint)sizeof(nint));
        for (var slot = 0; slot < Slots; slot++)
        {
            table[slot] = (nint)(delegate* unmanaged[Stdcall]<nint, int>)&WrongSlot;
        }

        if (id is not null)
        {
            (table[0], table[1], table[2]) = ((nint)(delegate* unmanaged[Stdcall]<nint, int>)&Acquire,
                (nint)(delegate* unmanaged[Stdcall]<nint, int>)&Release, (nint)(delegate* unmanaged[Stdcall]<nint, char*, nint*, int>)&Query);
        }

        foreach (var (slot, call) in calls)
        {
            table[slot] = call;
        }

        var item = new Item(id ?? "IADLXSystem", (nint)self);
        (self[0], ((int*)self)[2]) = ((nint)table, _items.Count);
        _items.Add(item);
        _memory.AddRange([(nint)table, (nint)self]);
        return item;
    }

    private nint Text(string text)
    {
        if (!_strings.TryGetValue(text, out var pointer))
        {
            _strings[text] = pointer = Marshal.StringToCoTaskMemUTF8(text);
        }

        return pointer;
    }

    private sealed class Item(string id, nint pointer)
    {
        public string Id { get; } = id;

        public nint Pointer { get; } = pointer;

        public int Holds { get; set; }

        public bool Dead { get; set; }

        public List<Item> Children { get; } = [];

        public (int Temperature, int Speed) Point { get; set; }

        public (int Temperature, int Speed)[] Curve { get; set; } = [];

        public bool ZeroRpm { get; set; }
    }
}
