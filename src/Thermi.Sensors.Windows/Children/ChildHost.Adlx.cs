using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// What the GPUs' child needs of the cards ADLX tunes beyond their duties (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md):
/// each card's curve and Zero RPM state as found, from its mark, on every line that holds, adopts or gives it back, as no
/// child knows what was there before thermi once a dead one wrote its curve; the reset a first write may make, on the next
/// line alone; and the cards the child read let go of as another program's.
/// </summary>
internal sealed partial class ChildHost
{
    private readonly HashSet<string> _reset = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, CardFans> _found = new Dictionary<string, CardFans>(StringComparer.Ordinal);

    /// <summary>The cards ADLX tunes the child read let go of, writing nothing, as another program set their curve.</summary>
    public IReadOnlyList<string> Taken
    {
        get
        {
            lock (_lock)
            {
                return _read is not null && _last?.Taken is { } taken ? taken : [];
            }
        }
    }

    public void Tune(IReadOnlyDictionary<string, CardFans> found, IReadOnlyCollection<string> reset)
    {
        lock (_lock)
        {
            _found = found;
            _reset.UnionWith(reset);
        }
    }

    private CoolerLine Tuned(CoolerLine line)
    {
        var named = line.All ? _found.Keys : line.Duties.Keys.Concat(line.Adopt);
        var found = named.Distinct(StringComparer.Ordinal).Where(_found.ContainsKey)
            .ToDictionary(control => control, control => _found[control], StringComparer.Ordinal);
        var reset = _reset.Where(line.Duties.ContainsKey).ToList();
        _reset.Clear();
        return line with { Found = found.Count > 0 ? found : null, Reset = reset.Count > 0 ? reset : null };
    }
}
