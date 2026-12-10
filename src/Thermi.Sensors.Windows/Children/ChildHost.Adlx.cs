using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// What the GPUs' child needs of the cards ADLX tunes beyond their duties (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md):
/// each card's curve and Zero RPM state as found, from its mark, on every line that holds or adopts it, and on a give-back
/// child's, which the child keeps for the card's way back, as no child knows what was there before thermi once a dead one
/// wrote its curve; the reset a first write may make, on the next line alone; the cards that may be held soon, whose found
/// state the child reads; the coolers handed over whose marks say Overdrive 5 held them, which ADLX then never takes; and
/// the cards the child read let go of as another program's.
/// </summary>
internal sealed partial class ChildHost
{
    private readonly HashSet<string> _reset = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _find = [];
    private IReadOnlyDictionary<string, CardFans> _found = new Dictionary<string, CardFans>(StringComparer.Ordinal);
    private IReadOnlySet<string> _overdrive = new HashSet<string>(StringComparer.Ordinal);
    private bool _adlxTooOld;

    /// <summary>Whether a GPUs' child said the driver's ADLX is older than 1.4, which an AMD card from RX 6000 on needs.</summary>
    public bool AdlxTooOld
    {
        get
        {
            lock (_lock)
            {
                return _adlxTooOld;
            }
        }
    }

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

    /// <summary>
    /// Whether the child read's coolers are as it offers them once a line of the host's woke ADLX in it: before, an AMD card
    /// ADLX may tune is offered as Overdrive 5's, to wait for its calibration, but neither calibrated nor held.
    /// </summary>
    public bool Settled
    {
        get
        {
            lock (_lock)
            {
                return _read is null || _last is not { Coolers.Count: > 0 } last || last.HeardLine > 0;
            }
        }
    }

    public void Tune(
        IReadOnlyDictionary<string, CardFans> found, IReadOnlyCollection<string> reset, IReadOnlyList<string> find, IReadOnlySet<string> overdrive)
    {
        lock (_lock)
        {
            (_found, _find, _overdrive) = (found, find, overdrive);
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
        var overdrive = line.Adopt.Where(_overdrive.Contains).ToList();
        return line with
        {
            Found = found.Count > 0 ? found : null,
            Reset = reset.Count > 0 ? reset : null,
            Find = _find.Count > 0 ? _find : null,
            Overdrive = overdrive.Count > 0 ? overdrive : null,
        };
    }
}
