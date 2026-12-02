using System.ComponentModel;
using System.Globalization;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;
using Thermi.Sensors.Windows.Reading;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>How long the host waits on its GPUs' processes; shorter in tests.</summary>
internal sealed record GpuPeriods
{
    /// <summary>How long the first read after none waits for a new child's first line.</summary>
    public TimeSpan FirstWait { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan FirstLine { get; init; } = ChildSilence.FirstLine;

    public TimeSpan Quiet { get; init; } = ChildSilence.Quiet;

    public TimeSpan Rest { get; init; } = ChildRests.FirstRest;

    /// <summary>How long a child outlives the host's last read, so calls of <c>thermi-cli</c> in a row reuse it.</summary>
    public TimeSpan Linger { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>How often a new child looks for the GPUs again, as the host's rescan does for its own devices.</summary>
    public TimeSpan Rescan { get; init; } = LhmSensorSource.RescanEvery;

    /// <summary>How long a replaced child has to exit once its pipe closed, before it is ended.</summary>
    public TimeSpan Retire { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>The command that starts a GPUs' process, and its periods.</summary>
internal sealed record GpuChildren(string Exe, IReadOnlyList<string> Args)
{
    public GpuPeriods Periods { get; init; } = new();

    /// <summary>This very executable, from the host's own folder.</summary>
    public static GpuChildren Shipped => new(Environment.ProcessPath!, ["--gpus"]);
}

/// <summary>
/// The host's side of its GPUs' processes (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md). A child starts
/// with the host's first read after it had none, and the child read is replaced, without a second's blank, when it asks for
/// a successor or the rescan comes due: the next starts, and once its first line came, the old one's pipe closes. One that
/// exits or falls silent is a death, logged with its exit code, and the next starts once <see cref="ChildRests"/> allows,
/// while the GPUs' last values age out. Each second a tick of the host's own counts the silences, ends a replaced child
/// that has not exited, and every child a minute after the host's last read.
/// </summary>
internal sealed class GpuHost : IDisposable
{
    private const int SaidPerMinute = 10;

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time;
    private readonly GpuStart _start;
    private readonly GpuPeriods _periods;
    private readonly Action<string> _log;
    private readonly Action<string, TimeSpan, string?> _slow;
    private readonly ChildRests _rests;
    private readonly Lock _lock = new();
    private readonly List<(IGpuChild Child, long Closed)> _retiring = [];
    private Child? _read;
    private Child? _starting;
    private GpuLine? _last;
    private IReadOnlySet<string> _own = new HashSet<string>();
    private long _lastRead;
    private int _reads;
    private ITimer? _ticks;
    private bool _disposed;

    /// <param name="time">The host's clock, whose counter the children's lines are stamped on.</param>
    /// <param name="start">What starts a child.</param>
    /// <param name="periods">How long the host waits on its children.</param>
    /// <param name="log">Where a death, a late first line and a child that could not start are said.</param>
    /// <param name="slow">Where a GPU's slow or failed read is said, as the host says its own devices'.</param>
    public GpuHost(TimeProvider time, GpuStart start, GpuPeriods periods, Action<string> log, Action<string, TimeSpan, string?> slow)
    {
        (_time, _start, _periods, _log, _slow) = (time, start, periods, log, slow);
        _rests = new ChildRests(time, periods.Rest);
    }

    /// <summary>
    /// A read begins. The first after none, with no child and no rest holding the next back, starts one, and the task ends
    /// once its first line came, or <see cref="GpuPeriods.FirstWait"/> after its start, while the host reads its own devices.
    /// Any later read waits for nothing: the tick starts a child it lacks. Each read begun is ended with <see cref="End"/>.
    /// </summary>
    public Task BeginAsync()
    {
        Child? started;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var first = _ticks is null || (_reads == 0 && _time.GetElapsedTime(_lastRead) >= _periods.Linger);
            _reads++;
            _ticks ??= _time.CreateTimer(_ => Ticked(), null, Tick, Tick);
            started = first && _read is null && _starting is null && _rests.Left == TimeSpan.Zero ? Start() : null;
        }

        return started is null
            ? Task.CompletedTask
            : started.First.Task.WaitAsync(_periods.FirstWait, _time)
                .ContinueWith(late => _ = late.Exception, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>
    /// A read ends, however it ended. The children outlive its end, not its start: a first read that waited past
    /// <see cref="GpuPeriods.Linger"/> for its child would otherwise see that child retired unread, and its death untold.
    /// </summary>
    public void End()
    {
        lock (_lock)
        {
            _reads--;
            _lastRead = _time.GetTimestamp();
        }
    }

    /// <summary>The GPUs' sensors of the last line as they go out now, none of <paramref name="own"/>; none before a first line.</summary>
    public IReadOnlyList<RawSensor> Sensors(IReadOnlySet<string> own)
    {
        lock (_lock)
        {
            _own = own;
            return _last is null ? [] : GpuLines.Take(_last, own, _time.GetTimestamp(), _time);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _ticks?.Dispose();
            foreach (var child in new[] { _read?.Process, _starting?.Process }.Concat(_retiring.Select(each => each.Child)).OfType<IGpuChild>())
            {
                child.Kill();
                child.Dispose();
            }

            (_read, _starting) = (null, null);
            _retiring.Clear();
        }
    }

    private void Ticked()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var reading = _reads > 0 || _time.GetElapsedTime(_lastRead) < _periods.Linger;
            if (!reading)
            {
                Retire(_read);
                Retire(_starting);
                (_read, _starting) = (null, null);
            }

            Check(_read);
            Check(_starting);
            EndRetired();
            if (reading && _starting is null && _rests.Left == TimeSpan.Zero
                && (_read is null || _read.Asked || _time.GetElapsedTime(_read.Started) >= _periods.Rescan))
            {
                Start();
            }

            if (!reading && _retiring.Count == 0)
            {
                _ticks?.Dispose();
                _ticks = null;
            }
        }
    }

    // A child that could not start is a death too, so a PC where it never can tries once a rest.
    private Child? Start()
    {
        try
        {
            _starting = new Child(_start(Heard), new ChildSilence(_time, _periods.FirstLine, _periods.Quiet), _time.GetTimestamp());
            _rests.Started();
            return _starting;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            _rests.Died();
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"The GPUs' process could not start ({ex.Message}), so the GPUs read nothing; it is tried again in {_rests.Left.TotalSeconds:0} s."));
            return null;
        }
    }

    private void Check(Child? child)
    {
        if (child is null)
        {
            return;
        }

        if (child.Process.Exit is { } code)
        {
            Died(child, string.Create(CultureInfo.InvariantCulture, $"ended with exit code 0x{code:X8}"));
        }
        else if (child.Silence.Tick())
        {
            child.Process.Kill();
            Died(child, child.Heard
                ? string.Create(CultureInfo.InvariantCulture, $"wrote no line for {_periods.Quiet.TotalSeconds:0} s, so it was ended")
                : string.Create(CultureInfo.InvariantCulture, $"wrote no first line within {_periods.FirstLine.TotalSeconds:0} s, so it was ended"));
        }
    }

    private void Died(Child child, string how)
    {
        if (child == _read)
        {
            _read = null;
        }
        else
        {
            _starting = null;
        }

        _rests.Died();
        child.Process.Dispose();
        child.First.TrySetResult();
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"The GPUs' process {child.Process.Id} {how}. Windows' Application log names the module of a fault. "
                + $"The next starts in {_rests.Left.TotalSeconds:0} s; the other devices are read meanwhile."));
    }

    // A replaced child exits at its next line, as its pipe is closed; one that does not is ended.
    private void Retire(Child? child)
    {
        if (child is not null)
        {
            child.Process.Close();
            _retiring.Add((child.Process, _time.GetTimestamp()));
        }
    }

    private void EndRetired()
    {
        foreach (var (child, closed) in _retiring.ToList())
        {
            if (child.Exit is not null)
            {
                child.Dispose();
                _retiring.Remove((child, closed));
            }
            else if (_time.GetElapsedTime(closed) >= _periods.Retire)
            {
                child.Kill();
            }
        }
    }

    // On the child's own thread: a line of one replaced or dead since is not read.
    private void Heard(IGpuChild process, GpuLine line)
    {
        lock (_lock)
        {
            var child = _read?.Process == process ? _read : _starting?.Process == process ? _starting : null;
            if (child is null)
            {
                return;
            }

            child.Silence.Line();
            if (!child.Heard)
            {
                First(child);
            }

            _last = GpuLines.Heard(line, _time.GetTimestamp());
            _rests.Read();
            if (line.Successor && !child.Asked)
            {
                child.Asked = true;
                _rests.Asked();
            }

            Say(child, line);
        }
    }

    // The first line makes a starting child the one read, and closes the pipe of the one it replaces.
    private void First(Child child)
    {
        child.Heard = true;
        var took = _time.GetElapsedTime(child.Started);
        if (took > _periods.FirstWait)
        {
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"The GPUs' process {child.Process.Id} wrote its first line {took.TotalSeconds:0.0} s after it started, "
                    + $"later than the {_periods.FirstWait.TotalSeconds:0} s a first read waits for it."));
        }

        Retire(_read);
        (_read, _starting) = (child, null);
        child.First.TrySetResult();
    }

    // Only a GPU the host took, by the name its sensors go out under: the child names its own devices, so it is held to
    // a few entries a minute, each cut short.
    private void Say(Child child, GpuLine line)
    {
        if (line.Slow.Count == 0)
        {
            return;
        }

        var kept = GpuLines.Take(line, _own, _time.GetTimestamp(), _time).Select(sensor => sensor.Hardware).ToHashSet(StringComparer.Ordinal);
        foreach (var slow in line.Slow.Where(slow => kept.Contains(slow.Name)))
        {
            if (_time.GetElapsedTime(child.SaidSince) >= TimeSpan.FromMinutes(1))
            {
                (child.SaidSince, child.Said) = (_time.GetTimestamp(), 0);
            }

            if (child.Said++ < SaidPerMinute)
            {
                _slow(Cut(slow.Name), TimeSpan.FromSeconds(slow.Seconds), slow.Failed is { } failed ? Cut(failed) : null);
            }
        }
    }

    private static string Cut(string said) => said.Length > 200 ? said[..200] : said;

    private sealed class Child(IGpuChild process, ChildSilence silence, long started)
    {
        public IGpuChild Process { get; } = process;

        public ChildSilence Silence { get; } = silence;

        public long Started { get; } = started;

        public TaskCompletionSource First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Heard { get; set; }

        public bool Asked { get; set; }

        public long SaidSince { get; set; } = started;

        public int Said { get; set; }
    }
}
