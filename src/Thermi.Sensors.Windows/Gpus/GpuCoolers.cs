using LibreHardwareMonitor.Hardware;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>A cooler the GPUs' child can set: what it tells the host of it, and the library's control.</summary>
internal sealed record CoolerControl(CoolerOffer Offer, IControl Control);

/// <summary>What the child's line tells of its coolers, taken at once: those held, whether it kept them, and the host's last line it read.</summary>
internal sealed record CoolersSaid(IReadOnlyList<string> Holding, bool Kept, long Heard)
{
    /// <summary>The coolers it can set: LibreHardwareMonitor's, but on a card ADLX tunes, and ADLX's.</summary>
    public IReadOnlyList<CoolerOffer> Offers { get; init; } = [];

    /// <summary>The cards ADLX tunes it let go of, writing nothing, as another program set their curve.</summary>
    public IReadOnlyList<string> Taken { get; init; } = [];
}

/// <summary>
/// The GPUs' child's side of the coolers (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): it
/// reads the host's <see cref="CoolerLine"/>s from its own pipe and sets each duty through the library's control, never
/// under the driver's minimum, and gives back with <see cref="IControl.SetDefault"/> each cooler a line leaves out. NVIDIA's
/// manual mode outlives the process that set it, so its dead-man switch gives every held cooler back and ends the process
/// once the host wrote no line for <see cref="Silence"/>, or its pipe broke, which only a held cooler arms. A replaced
/// child told to keep its coolers leaves them as they are for its successor, which adopts them; a give-back child, started
/// after a death, hands back every NVIDIA cooler it opened, whatever its index now, and the AMD ones the host names, with
/// the host's first line, and ends, or as its pipe breaks; the host ends one that hears nothing.
/// </summary>
internal sealed class GpuCoolers : IDisposable
{
    /// <summary>How long the host may write no line before the child gives its coolers back and ends.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly Func<IReadOnlyList<CoolerControl>> _controls;
    private readonly Action<int> _end;
    private readonly ITimer _ticks;
    private readonly bool _givesBack;
    private long _heardAt;
    private long _heard;
    private bool _kept;
    private bool _ended;

    /// <param name="time">The clock the silence is counted on.</param>
    /// <param name="controls">The coolers the child opened; none before its GPUs opened.</param>
    /// <param name="end">Ends the process with its code, once every cooler went back.</param>
    /// <param name="givesBack">A give-back child's: it ends once the host's first line handed every cooler back.</param>
    /// <param name="adlx">The cards ADLX tunes, which LibreHardwareMonitor's control then never touches.</param>
    public GpuCoolers(TimeProvider time, Func<IReadOnlyList<CoolerControl>> controls, Action<int> end, bool givesBack = false, IAdlxFans? adlx = null)
    {
        (_time, _controls, _end, _givesBack) = (time, controls, end, givesBack);
        _ = adlx;
        _heardAt = time.GetTimestamp();
        _ticks = time.CreateTimer(_ => Ticked(), null, Tick, Tick);
    }

    /// <summary>Reads the host's lines from <paramref name="input"/> until it breaks, on the caller's thread.</summary>
    public void Listen(Stream input)
    {
        var chunk = new byte[4096];
        var lines = new LineBuffer(CoolerLines.MaxLength, dropLong: true, dropped: () => { });
        try
        {
            int count;
            while ((count = input.Read(chunk)) > 0)
            {
                lines.Add(chunk.AsSpan(0, count), each =>
                {
                    if (CoolerLines.Read(each) is { } line && Heard(line))
                    {
                        _end(0);
                    }
                });
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The host closed its end, or ended.
        }

        Leave();
    }

    /// <summary>Every held cooler back to its card's own mode, as the process ends: what it writes later is not set.</summary>
    public void GiveBack() => GaveBack();

    // Whether any cooler was held.
    private bool GaveBack()
    {
        lock (_lock)
        {
            _ended = true;
            foreach (var cooler in _controls().Where(cooler => _held.Contains(cooler.Offer.Control)))
            {
                cooler.Control.SetDefault();
            }

            var held = _held.Count > 0;
            _held.Clear();
            return held;
        }
    }

    /// <summary>What the child's line tells now, so the host clears a mark only once a cooler went back.</summary>
    public CoolersSaid Said()
    {
        lock (_lock)
        {
            return new([.. _held], _kept, _heard) { Offers = [.. _controls().Select(cooler => cooler.Offer)] };
        }
    }

    public void Dispose() => _ticks.Dispose();

    // Whether a give-back child is done.
    private bool Heard(CoolerLine line)
    {
        lock (_lock)
        {
            if (_ended)
            {
                return false;
            }

            _heard = line.Seq;
            if (line.Keep)
            {
                (_ended, _kept) = (true, true);
                _held.Clear();
                return false;
            }

            if (_givesBack)
            {
                SetEveryDefault(line.All ? null : line.Adopt);
                return true;
            }

            _heardAt = _time.GetTimestamp();
            var controls = _controls();
            _held.UnionWith(line.Adopt.Where(control => controls.Any(cooler => cooler.Offer.Control == control)));
            foreach (var cooler in controls)
            {
                var control = cooler.Offer.Control;
                if (line.Duties.TryGetValue(control, out var duty))
                {
                    cooler.Control.SetSoftware((float)Math.Max(duty, cooler.Offer.Minimum));
                    _held.Add(control);
                }
                else if (_held.Remove(control))
                {
                    cooler.Control.SetDefault();
                }
            }

            return false;
        }
    }

    // Every NVIDIA cooler, whose index may have moved since a driver's reset, and the others the host names: an AMD card's
    // own mode, set where no one held it, would undo the person's tuning in AMD's software; every one, with none named,
    // where no file tells which were held.
    private void SetEveryDefault(IReadOnlyList<string>? named)
    {
        _ended = true;
        _held.Clear();
        foreach (var cooler in _controls().Where(cooler => named is null || cooler.Offer.Kind == "GpuNvidia" || named.Contains(cooler.Offer.Control)))
        {
            cooler.Control.SetDefault();
        }
    }

    private void Ticked()
    {
        lock (_lock)
        {
            if (_ended || _held.Count == 0 || _time.GetElapsedTime(_heardAt) < Silence)
            {
                return;
            }
        }

        Leave();
    }

    // A child that held no cooler leaves as it did before it read the host, at its next line once its output breaks; a
    // give-back child whose pipe broke hands every cooler back all the same, as no other child writes while it runs.
    private void Leave()
    {
        if (_givesBack)
        {
            lock (_lock)
            {
                SetEveryDefault([]);
            }

            _end(ChildExits.Unheard);
        }
        else if (GaveBack())
        {
            _end(ChildExits.Unheard);
        }
    }
}
