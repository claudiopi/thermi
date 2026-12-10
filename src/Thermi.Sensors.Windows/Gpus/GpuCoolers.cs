using LibreHardwareMonitor.Hardware;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus.Adlx;

namespace Thermi.Sensors.Windows.Gpus;

internal sealed record CoolerControl(CoolerOffer Offer, IControl Control);

/// <summary>What the child's line tells of its coolers, taken at once: those held, whether it kept them, and the host's last line it read.</summary>
internal sealed record CoolersSaid(IReadOnlyList<string> Holding, bool Kept, long Heard)
{
    /// <summary>The coolers it can set: LibreHardwareMonitor's, but on a card ADLX tunes or, once a line woke it, may yet tune, and ADLX's.</summary>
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
/// the host's first line, and ends, or as its pipe breaks; the host ends one that hears nothing. A card ADLX tunes goes
/// through <see cref="AdlxCoolers"/> alone, the same ways, and the library's control never touches it; a cooler a line
/// hands over whose mark says Overdrive 5 held it goes back or is adopted through it, freed before ADLX starts.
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
    private readonly AdlxCoolers _adlx;
    private long _heardAt;
    private long _heard;
    private bool _kept;
    private bool _ended;

    /// <param name="time">The clock the silence is counted on.</param>
    /// <param name="controls">The coolers the child opened; none before its GPUs opened.</param>
    /// <param name="end">Ends the process with its code, once every cooler went back.</param>
    /// <param name="givesBack">A give-back child's: it ends once the host's first line handed every cooler back.</param>
    /// <param name="adlx">The cards ADLX tunes, which LibreHardwareMonitor's control then never touches.</param>
    public GpuCoolers(
        TimeProvider time, Func<IReadOnlyList<CoolerControl>> controls, Action<int> end, bool givesBack = false, IAdlxFans? adlx = null)
    {
        (_time, _controls, _end, _givesBack) = (time, controls, end, givesBack);
        _adlx = new AdlxCoolers(adlx ?? NoAdlxFans.Instance);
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
                    if (CoolerLines.Read(each) is { } line && Heard(line) is { } code)
                    {
                        _end(code);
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

    // Whether any cooler was held, and whether each card ADLX tunes read back what went back.
    private (bool Held, bool Back) GaveBack()
    {
        lock (_lock)
        {
            _ended = true;
            foreach (var cooler in Lhm().Where(cooler => _held.Contains(cooler.Offer.Control)))
            {
                cooler.Control.SetDefault();
            }

            var held = _held.Count > 0 || _adlx.Any;
            _held.Clear();
            return (held, _adlx.GiveBack());
        }
    }

    /// <summary>What the child's line tells now, so the host clears a mark only once a cooler went back.</summary>
    public CoolersSaid Said()
    {
        lock (_lock)
        {
            return new([.. _held, .. _adlx.Holding], _kept, _heard)
            {
                Offers = [.. _controls().Where(cooler => _adlx.Offered(cooler.Offer.Control)).Select(cooler => cooler.Offer), .. _adlx.Offers()],
                Taken = _adlx.Taken,
            };
        }
    }

    public void Dispose() => _ticks.Dispose();

    // A give-back child's exit code once it is done.
    private int? Heard(CoolerLine line)
    {
        lock (_lock)
        {
            if (_ended)
            {
                return null;
            }

            _heard = line.Seq;
            if (line.Keep)
            {
                (_ended, _kept) = (true, true);
                _held.Clear();
                _adlx.Keep();
                return null;
            }

            _adlx.Overdrive(line);
            _adlx.Wake();
            if (_givesBack)
            {
                return SetEveryDefault(line.All ? null : line.Adopt, line) ? 0 : ChildExits.NotBack;
            }

            _heardAt = _time.GetTimestamp();
            var controls = Lhm();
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

            _adlx.Heard(line);
            return null;
        }
    }

    // LibreHardwareMonitor's coolers it writes: none on a card ADLX tunes or may yet tune, whose Overdrive 5 call would be a
    // second writer.
    private List<CoolerControl> Lhm() => [.. _controls().Where(cooler => !_adlx.Tunes(cooler.Offer.Control))];

    // Every NVIDIA cooler, whose index may have moved since a driver's reset, and the others the host names: an AMD card's
    // own mode, set where no one held it, would undo the person's tuning in AMD's software; every one, with none named,
    // where no file tells which were held. A card ADLX tunes gets what the host's line says was found: whether each read it back.
    private bool SetEveryDefault(IReadOnlyList<string>? named, CoolerLine? line)
    {
        _ended = true;
        _held.Clear();
        foreach (var cooler in Lhm().Where(cooler => named is null || cooler.Offer.Kind == "GpuNvidia" || named.Contains(cooler.Offer.Control)))
        {
            cooler.Control.SetDefault();
        }

        return line is null || _adlx.GiveNamedBack(line, _controls().Select(cooler => cooler.Offer.Control));
    }

    private void Ticked()
    {
        lock (_lock)
        {
            if (_ended || (_held.Count == 0 && !_adlx.Any) || _time.GetElapsedTime(_heardAt) < Silence)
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
                SetEveryDefault([], null);
            }

            _end(ChildExits.Unheard);
        }
        else if (GaveBack() is { Held: true } gave)
        {
            _end(gave.Back ? ChildExits.Unheard : ChildExits.NotBack);
        }
    }
}
