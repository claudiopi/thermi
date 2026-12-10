using System.Runtime.InteropServices;

namespace Thermi.Windows.Tests.Sensors.Gpus;

/// <summary>The fake's objects: each one's table, filled with the slots it answers, and its index among the items.</summary>
internal sealed unsafe partial class FakeAdlx
{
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
        _gpus = [Gpu(Twin + "8"), Gpu(Twin + "9"), Gpu(Matched)];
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
