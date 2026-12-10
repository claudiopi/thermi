using LibreHardwareMonitor.Hardware;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>A cooler the GPUs' child can set: what it tells the host of it, and the library's control.</summary>
internal sealed record CoolerControl(CoolerOffer Offer, IControl Control);

/// <summary>
/// The GPUs' child's side of the coolers (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): it
/// reads the host's <see cref="CoolerLine"/>s from its own pipe and sets each duty through the library's control, never
/// under the driver's minimum, and gives back with <see cref="IControl.SetDefault"/> each cooler a line leaves out. NVIDIA's
/// manual mode outlives the process that set it, so its dead-man switch gives every held cooler back and ends the process
/// once the host wrote no line for <see cref="Silence"/>, or its pipe broke, which only a held cooler arms.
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
    private long _heardAt;
    private bool _ended;

    /// <param name="time">The clock the silence is counted on.</param>
    /// <param name="controls">The coolers the child opened; none before its GPUs opened.</param>
    /// <param name="end">Ends the process with its code, once every cooler went back.</param>
    public GpuCoolers(TimeProvider time, Func<IReadOnlyList<CoolerControl>> controls, Action<int> end)
    {
        (_time, _controls, _end) = (time, controls, end);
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
                    if (CoolerLines.Read(each) is { } line)
                    {
                        Heard(line);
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

    /// <summary>The coolers held now, which the child's line tells the host, so it clears a mark only once one went back.</summary>
    public IReadOnlyList<string> Holding
    {
        get
        {
            lock (_lock)
            {
                return [.. _held];
            }
        }
    }

    public void Dispose() => _ticks.Dispose();

    private void Heard(CoolerLine line)
    {
        lock (_lock)
        {
            if (_ended)
            {
                return;
            }

            _heardAt = _time.GetTimestamp();
            foreach (var cooler in _controls())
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

    // A child that held no cooler leaves as it did before it read the host, at its next line once its output breaks.
    private void Leave()
    {
        if (GaveBack())
        {
            _end(ChildExits.Unheard);
        }
    }
}
