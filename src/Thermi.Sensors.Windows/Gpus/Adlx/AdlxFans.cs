using Thermi.Core.Sensors.Children;
using static Thermi.Sensors.Windows.Gpus.Adlx.AdlxCalls;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>An AMD GPU as LibreHardwareMonitor names it: its PnP id, and its fan control's id and name.</summary>
internal sealed record AmdControl(string DeviceId, string Control, string Name);

/// <summary>
/// The cards ADLX tunes (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), in the GPUs' child: none until
/// LibreHardwareMonitor named an AMD GPU and the host's first line woke it, nor where the driver's ADLX is missing or older
/// than 1.4. ADLX starts on its own,
/// not through the library's ADL, and where it cannot, as before anyone signs in at the PC, it is tried again every
/// <see cref="Again"/>. A card is a GPU the library names, matched by its PnP id as the library matches its own, alone in
/// claiming that control, whose manual fan tuning ADLX supports and reads; any other control is the library's from then on,
/// as is one a line handed over held through Overdrive 5. A card once matched stays listed, answering an
/// orphan's result while ADLX is down; an orphan's result, at a sign-out, lets every object go unreleased, as ADLX freed
/// them, and nothing more is called until ADLX starts again. Every call to ADLX holds one lock, whichever thread makes it:
/// ADLX asks no thread of its own.
/// </summary>
internal sealed class AdlxFans(Func<AdlxExports?> load, Func<IReadOnlyList<AmdControl>> gpus, TimeProvider time, AdlxNews news)
    : IAdlxFans, IDisposable
{
    /// <summary>How long after ADLX failed to start, or orphaned its objects, it is tried again.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(5);

    private static readonly Version Oldest = new(1, 4);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, KeptCard> _kept = new(StringComparer.Ordinal);
    private readonly HashSet<string> _free = new(StringComparer.Ordinal);
    private readonly List<TunedCard> _bound = [];
    private AdlxExports? _exports;
    private bool _absent;
    private bool _disposed;
    private bool _woken;
    private long? _failedAt;
    private nint _system;
    private nint _services;
    private KeptCard[] _cards = [];

    /// <summary>The GPUs' child's: ADLX from System32, once the library named an AMD GPU.</summary>
    public static AdlxFans ForThisPc(Func<IReadOnlyList<AmdControl>> gpus, TimeProvider time) =>
        new(AdlxLibrary.Load, gpus, time, new AdlxNews());

    public AdlxNews News => news;

    public IReadOnlyList<IAdlxCard> Cards()
    {
        lock (_lock)
        {
            if (_woken)
            {
                TryStart();
            }

            return _cards;
        }
    }

    public void Wake()
    {
        lock (_lock)
        {
            _woken = true;
            TryStart();
        }
    }

    // The library is loaded and its version asked at the first question, which starts nothing, so a PC whose ADLX is missing
    // or too old leaves every control to the library before any line woke ADLX.
    public bool MayTune(string control)
    {
        lock (_lock)
        {
            return _kept.ContainsKey(control) || (!_free.Contains(control) && gpus().Any(gpu => gpu.Control == control) && Exports() is not null);
        }
    }

    public void Free(string control)
    {
        lock (_lock)
        {
            if (!_kept.ContainsKey(control))
            {
                _free.Add(control);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Stop(release: true);
            _disposed = true;
        }
    }

    public T Locked<T>(Func<T> call)
    {
        lock (_lock)
        {
            return call();
        }
    }

    /// <summary>A call answered that ADLX orphaned its objects: they are let go unreleased, and ADLX started again later.</summary>
    public void Orphaned()
    {
        news.State(AdlxSaying.Orphaned);
        Stop(release: false);
        _failedAt = time.GetTimestamp();
    }

    private void TryStart()
    {
        if (_absent || _disposed || _system != 0 || (_failedAt is { } at && time.GetElapsedTime(at) < Again)
            || gpus() is not { Count: > 0 } named || Exports() is not { } exports)
        {
            return;
        }

        var code = AdlxLibrary.Initialize(exports, out _system);
        if (Result(code) != AdlxResult.Ok || _system == 0)
        {
            _system = 0;
            Failed(code, null);
            return;
        }

        var list = (nint)0;
        var services = Get(_system, GetGpuTuningServices, out _services);
        var listed = services == AdlxResult.Ok ? Get(_system, GetGpus, out list) : services;
        if (listed != AdlxResult.Ok)
        {
            Ended(listed);
            return;
        }

        var claims = Claims(list, named, out var result);
        if (result != AdlxResult.Orphan)
        {
            Drop(list);
            result = Bind(claims, named);
        }

        if (result != AdlxResult.Ok)
        {
            Ended(result);
            return;
        }

        _failedAt = null;
        news.State(AdlxSaying.Started, number: _bound.Count);
    }

    // Each GPU ADLX lists, with the library's control its PnP id names; an orphan's result stops the listing.
    private static List<(nint Gpu, AmdControl? Control)> Claims(nint list, IReadOnlyList<AmdControl> named, out AdlxResult result)
    {
        var claims = new List<(nint, AmdControl?)>();
        result = AdlxResult.Ok;
        for (var index = 0; result != AdlxResult.Orphan && index < Count(list); index++)
        {
            result = At(list, index, out var gpu);
            var pnp = "";
            result = result == AdlxResult.Ok ? Text(gpu, PnpString, out pnp) : result;
            claims.Add((gpu, result == AdlxResult.Ok ? Named(named, pnp) : null));
        }

        return result == AdlxResult.Orphan ? [] : claims;
    }

    // Every control the library names is decided here, for the life of the process: a card ADLX tunes, or free for the
    // library, as a control no GPU claims, one two GPUs claim, as twin cards whose strings stop short of their instance
    // would, one ADLX does not tune or failed to open, and one already freed, which a later start never takes from it.
    private AdlxResult Bind(List<(nint Gpu, AmdControl? Control)> claims, IReadOnlyList<AmdControl> named)
    {
        var counts = claims.Where(claim => claim.Control is not null).GroupBy(claim => claim.Control!.Control)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        _free.UnionWith(named.Select(gpu => gpu.Control).Where(control => !counts.ContainsKey(control) && !_kept.ContainsKey(control)));
        foreach (var (gpu, control) in claims)
        {
            var tunable = control is not null && counts[control.Control] == 1 && !_free.Contains(control.Control);
            var (answer, card) = tunable ? Card(gpu, control!) : (AdlxResult.Failed, null);
            if (answer == AdlxResult.Orphan)
            {
                return answer;
            }

            if (card is not null)
            {
                Keep(card);
                continue;
            }

            Drop(gpu);
            if (control is not null && !_kept.ContainsKey(control.Control))
            {
                _free.Add(control.Control);
            }
        }

        return AdlxResult.Ok;
    }

    private void Keep(TunedCard card)
    {
        _bound.Add(card);
        if (_kept.TryGetValue(card.Control, out var kept))
        {
            kept.Bind(card);
            return;
        }

        _kept[card.Control] = new KeptCard(card);
        _cards = [.. _kept.Values];
    }

    // The exports, loaded once; none, or a driver whose ADLX is older than 1.4, never offers a card.
    private AdlxExports? Exports()
    {
        if (_exports is not null || _absent)
        {
            return _exports;
        }

        var loaded = load();
        var version = loaded is { } exports ? AdlxLibrary.QueryVersion(exports) : null;
        if (version >= Oldest)
        {
            _exports = loaded;
            return loaded;
        }

        news.State(loaded is null ? AdlxSaying.Absent : AdlxSaying.TooOld, version?.ToString());
        _absent = true;
        return null;
    }

    // A GPU whose manual fan tuning ADLX supports and reads: its card, or none with ADLX's answer, Ok where it tunes no fan.
    private (AdlxResult Result, TunedCard? Card) Card(nint gpu, AmdControl control)
    {
        var fan = (nint)0;
        var result = Flag(_services, IsSupportedManualFanTuning, gpu, out var supported);
        if (result != AdlxResult.Ok || !supported)
        {
            return (result, null);
        }

        result = Get(_services, GetManualFanTuning, gpu, out var tuning);
        if (result == AdlxResult.Ok)
        {
            result = Query(tuning, "IADLXManualFanTuning1", out fan);
            Drop(tuning, result);
        }

        var card = result == AdlxResult.Ok && fan != 0 ? new TunedCard(this, _services, gpu, fan, control) : null;
        result = card?.Opened() ?? (result == AdlxResult.Ok ? AdlxResult.Failed : result);
        if (result == AdlxResult.Ok)
        {
            return (result, card);
        }

        Drop(fan, result);
        return (result, null);
    }

    // The library's GPU of a PnP string: the one whose string either holds, or of several, the one it equals.
    private static AmdControl? Named(IReadOnlyList<AmdControl> named, string pnp)
    {
        var matches = named.Where(each => Same(each.DeviceId, pnp)).ToList();
        var equal = matches.Where(each => string.Equals(each.DeviceId, pnp, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count == 1 ? matches[0] : equal.Count == 1 ? equal[0] : null;
    }

    // As LibreHardwareMonitor matches its D3D device to ADL's PnP string: either holds the other, whatever the case.
    private static bool Same(string library, string adlx) =>
        library.Length > 0 && adlx.Length > 0
        && (adlx.Contains(library, StringComparison.OrdinalIgnoreCase) || library.Contains(adlx, StringComparison.OrdinalIgnoreCase));

    // A start that failed past ADLXInitialize: everything let go, unreleased after an orphan's result, and tried again later.
    private void Ended(AdlxResult result)
    {
        Stop(release: result != AdlxResult.Orphan);
        Failed(0, result.ToString());
    }

    // ADLXInitialize's own answer, or what a later call's mapped to; said once until it changes.
    private void Failed(int code, string? result)
    {
        news.State(AdlxSaying.NotStarted, result, code);
        _failedAt = time.GetTimestamp();
    }

    // Each bound card and the services let go, released while ADLX holds them, and ADLX terminated; the kept cards stay.
    private void Stop(bool release)
    {
        foreach (var card in _bound)
        {
            card.Leave(release);
        }

        if (release)
        {
            AdlxCalls.Drop(_services);
        }

        if (_exports is { } exports && _system != 0)
        {
            AdlxLibrary.Terminate(exports);
        }

        _bound.Clear();
        (_services, _system) = (0, 0);
    }
}
