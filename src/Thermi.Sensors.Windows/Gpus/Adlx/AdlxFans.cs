using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static Thermi.Sensors.Windows.Gpus.Adlx.AdlxCalls;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>An AMD GPU as LibreHardwareMonitor names it: its PnP id, and its fan control's id and name.</summary>
internal sealed record AmdControl(string DeviceId, string Control, string Name);

/// <summary>
/// The cards ADLX tunes (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), in the GPUs' child: none until
/// LibreHardwareMonitor named an AMD GPU, nor where the driver's ADLX is missing or older than 1.4. ADLX starts on its own,
/// not through the library's ADL, and where it cannot, as before anyone signs in at the PC, it is tried again every
/// <see cref="Again"/>. A card is a GPU the library names, matched by its PnP id as the library matches its own, whose
/// manual fan tuning ADLX supports and reads. An orphan's result, at a sign-out, lets every object go unreleased, as ADLX
/// freed them, until ADLX starts again. Every call to ADLX holds one lock, whichever thread makes it: ADLX asks no thread
/// of its own.
/// </summary>
internal sealed partial class AdlxFans(Func<AdlxExports?> load, Func<IReadOnlyList<AmdControl>> gpus, TimeProvider time, ILogger logger)
    : IAdlxFans, IDisposable
{
    /// <summary>How long after ADLX failed to start, or orphaned its objects, it is tried again.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(5);

    private static readonly Version Oldest = new(1, 4);

    private readonly Lock _lock = new();
    private AdlxExports? _exports;
    private bool _never;
    private long? _failedAt;
    private int? _failure;
    private nint _system;
    private nint _services;
    private TunedCard[] _cards = [];

    /// <summary>The GPUs' child's: ADLX from System32, once the library named an AMD GPU; the child has no log of its own.</summary>
    public static AdlxFans ForThisPc(Func<IReadOnlyList<AmdControl>> gpus, TimeProvider time) =>
        new(AdlxLibrary.Load, gpus, time, NullLogger.Instance);

    public IReadOnlyList<IAdlxCard> Cards()
    {
        lock (_lock)
        {
            TryStart();
            return _cards;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Stop(release: true);
            _never = true;
        }
    }

    public T Locked<T>(Func<T> call)
    {
        lock (_lock)
        {
            return call();
        }
    }

    /// <summary>A card's call answered that ADLX orphaned its objects: they are let go unreleased, and ADLX started again later.</summary>
    public void Orphaned()
    {
        Orphans(logger);
        Stop(release: false);
        _failedAt = time.GetTimestamp();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No AMD card is tuned through ADLX: AMD's driver put no amdadlx64.dll in System32.")]
    private static partial void NoLibrary(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AMD's driver has ADLX {Version}, older than 1.4: update AMD's driver for thermi to set its fans.")]
    private static partial void TooOld(ILogger logger, Version? version);

    [LoggerMessage(Level = LogLevel.Information, Message = "ADLX did not start ({Code}), as before anyone signs in at the PC: thermi tries again.")]
    private static partial void NotStarted(ILogger logger, int code);

    [LoggerMessage(Level = LogLevel.Information, Message = "ADLX started, and tunes the fans of {Count} AMD cards.")]
    private static partial void Started(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ADLX orphaned its objects, as at a sign-out: thermi lets its cards go until it starts again.")]
    private static partial void Orphans(ILogger logger);

    private void TryStart()
    {
        if (_never || _system != 0 || (_failedAt is { } at && time.GetElapsedTime(at) < Again) || gpus() is not { Count: > 0 } named
            || Exports() is not { } exports)
        {
            return;
        }

        var code = AdlxLibrary.Initialize(exports, out _system);
        if (Result(code) != AdlxResult.Ok || _system == 0)
        {
            _system = 0;
            Failed(code);
            return;
        }

        var list = (nint)0;
        var services = Get(_system, GetGpuTuningServices, out _services);
        var listed = services == AdlxResult.Ok ? Get(_system, GetGpus, out list) : services;
        if (listed != AdlxResult.Ok)
        {
            Stop(release: listed != AdlxResult.Orphan);
            Failed(code);
            return;
        }

        var cards = new List<TunedCard>();
        for (var index = 0; index < Count(list); index++)
        {
            if (At(list, index, out var gpu) == AdlxResult.Ok && Card(gpu, named) is { } card)
            {
                cards.Add(card);
            }
        }

        Drop(list);
        (_cards, _failedAt, _failure) = ([.. cards], null, null);
        Started(logger, _cards.Length);
    }

    // The exports, loaded once; none, or a driver whose ADLX is older than 1.4, never offers a card.
    private AdlxExports? Exports()
    {
        if (_exports is null && load() is { } loaded)
        {
            var version = AdlxLibrary.QueryVersion(loaded);
            if (version is null || version < Oldest)
            {
                TooOld(logger, version);
                _never = true;
                return null;
            }

            _exports = loaded;
        }
        else if (_exports is null)
        {
            NoLibrary(logger);
            _never = true;
        }

        return _exports;
    }

    // A GPU the library names whose manual fan tuning ADLX supports and reads; any other is released at once.
    private TunedCard? Card(nint gpu, IReadOnlyList<AmdControl> named)
    {
        var fan = (nint)0;
        var control = Text(gpu, PnpString, out var pnp) == AdlxResult.Ok ? Named(named, pnp) : null;
        if (control is not null && Flag(_services, IsSupportedManualFanTuning, gpu, out var supported) == AdlxResult.Ok && supported
            && Get(_services, GetManualFanTuning, gpu, out var tuning) == AdlxResult.Ok)
        {
            _ = Query(tuning, "IADLXManualFanTuning1", out fan);
            Drop(tuning);
        }

        var card = fan == 0 ? null : new TunedCard(this, _services, gpu, fan, control!);
        if (card?.Opened() == true)
        {
            return card;
        }

        Drop(fan);
        Drop(gpu);
        return null;
    }

    // The library's GPU of a PnP string: the one whose string either holds, or of several, the one it equals; none where two
    // are alike, as twin cards whose strings stop short of their instance would be, so no card takes its twin's control.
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

    private void Failed(int code)
    {
        if (_failure != code)
        {
            NotStarted(logger, code);
        }

        (_failure, _failedAt) = (code, time.GetTimestamp());
    }

    // Each card and the services let go, released while ADLX holds them, and ADLX terminated.
    private void Stop(bool release)
    {
        foreach (var card in _cards)
        {
            card.Leave(release);
        }

        if (release)
        {
            Drop(_services);
        }

        if (_exports is { } exports && _system != 0)
        {
            AdlxLibrary.Terminate(exports);
        }

        (_cards, _services, _system) = ([], 0, 0);
    }
}
