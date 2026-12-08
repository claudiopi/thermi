using System.ComponentModel;
using System.Globalization;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// The host's side of one kind of child, the GPUs' (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md) or the
/// CPU's (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md). A child starts with the host's first read after it had
/// none, and the GPUs' is replaced, without a second's blank, when it asks for a successor or the rescan comes due: the
/// next starts, and once its first line came, the old one's pipe closes. One that exits is a death; one that falls silent
/// is ended, and is a death once it exited, logged with its exit code; the next starts only then, once
/// <see cref="ChildRests"/> allows, while its last values age out. Each second a tick of the host's own counts the
/// silences, ends a replaced child that has not exited, and every child a minute after the host's last read.
/// </summary>
internal sealed class ChildHost : IDisposable
{
    private const int SaidPerMinute = 10;

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time;
    private readonly ChildCommand _command;
    private readonly ChildStart _start;
    private readonly ChildPeriods _periods;
    private readonly ChildLogs _logs;
    private readonly ChildRests _rests;
    private readonly Lock _lock = new();
    private readonly List<(IChild Child, long Closed)> _retiring = [];
    private readonly List<HostedChild> _ending = [];
    private HostedChild? _read;
    private HostedChild? _starting;
    private ChildLine? _last;
    private IReadOnlySet<string> _own = new HashSet<string>();
    private long _lastRead;
    private int _reads;
    private ITimer? _ticks;
    private bool _disposed;

    public ChildHost(TimeProvider time, ChildCommand command, ChildStart start, ChildLogs logs)
    {
        (_time, _command, _start, _periods, _logs) = (time, command, start, command.Periods, logs);
        _rests = new ChildRests(time, _periods.Rest, command.Kind.SilenceRests);
    }

    private string Name => _command.Name;

    /// <summary>
    /// A read begins. The first after none, with no child, none ended still there and no rest holding the next back, starts
    /// one, and the task ends once its first line came, or <see cref="ChildPeriods.FirstWait"/> after its start, while the
    /// host reads its own devices. Any later read waits for nothing: the tick starts a child it lacks. Each read begun is
    /// ended with <see cref="End"/>.
    /// </summary>
    public Task BeginAsync()
    {
        HostedChild? started;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var first = _ticks is null || (_reads == 0 && _time.GetElapsedTime(_lastRead) >= _periods.Linger);
            _ticks ??= _time.CreateTimer(_ => Ticked(), null, Tick, Tick);
            started = first && _read is null && _starting is null && MayStart ? Start() : null;
            _reads++;
        }

        return started is null
            ? Task.CompletedTask
            : started.First.Task.WaitAsync(_periods.FirstWait, _time)
                .ContinueWith(late => _ = late.Exception, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>
    /// A read ends, however it ended. The children outlive its end, not its start: a first read that waited past
    /// <see cref="ChildPeriods.Linger"/> for its child would otherwise see that child retired unread, and its death untold.
    /// </summary>
    public void End()
    {
        lock (_lock)
        {
            _reads--;
            _lastRead = _time.GetTimestamp();
        }
    }

    /// <summary>The child's kind's sensors of its last line as they go out now, none of <paramref name="own"/>; none before a first line.</summary>
    public IReadOnlyList<RawSensor> Sensors(IReadOnlySet<string> own)
    {
        lock (_lock)
        {
            _own = own;
            return _last is null ? [] : ChildLines.Take(_last, _command.Kind, own, _time.GetTimestamp(), _time);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _ticks?.Dispose();
            var children = new[] { _read?.Process, _starting?.Process }
                .Concat(_ending.Select(each => each.Process))
                .Concat(_retiring.Select(each => each.Child));
            foreach (var child in children.OfType<IChild>())
            {
                child.Kill();
                child.Dispose();
            }

            (_read, _starting) = (null, null);
            _ending.Clear();
            _retiring.Clear();
        }
    }

    // A new child pins what the one ended or retired may still be in, as a driver's call, beside it: none starts while one is.
    private bool MayStart => _ending.Count == 0 && _retiring.Count == 0 && _rests.Left == TimeSpan.Zero;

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
            Ended();
            EndRetired();
            if (reading && _starting is null && MayStart && (_read is null || Replaced(_read)))
            {
                Start();
            }

            if (!reading && _retiring.Count == 0 && _ending.Count == 0)
            {
                _ticks?.Dispose();
                _ticks = null;
            }
        }
    }

    // Only a child with a rescan is ever replaced, the GPUs': the CPU neither comes nor goes.
    private bool Replaced(HostedChild child) =>
        _periods.Rescan is { } rescan && (child.Asked || _time.GetElapsedTime(child.Started) >= rescan);

    // A child that could not start is a death too, so a PC where it never can tries once a rest.
    private HostedChild? Start()
    {
        try
        {
            var silence = new ChildSilence(_time, _command.Kind, _periods.FirstLine, _periods.Quiet);
            _starting = new HostedChild(_start(Heard, Dropped), silence, _time.GetTimestamp());
            _rests.Started();
            _logs.Tell(string.Create(CultureInfo.InvariantCulture, $"The {Name} process {_starting.Process.Id} started."));
            return _starting;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            _rests.Died(fault: true);
            _logs.Warn(string.Create(
                CultureInfo.InvariantCulture,
                $"The {Name} process could not start ({ex.Message}), so its values are missing; it is tried again in {_rests.Left.TotalSeconds:0} s."));
            return null;
        }
    }

    private void Check(HostedChild? child)
    {
        if (child is null)
        {
            return;
        }

        if (child.Process.Exit is { } code)
        {
            Died(child, code);
        }
        else if (child.Silence.Tick())
        {
            child.Process.Kill();
            child.How = child.Heard
                ? string.Create(
                    CultureInfo.InvariantCulture, $"wrote {(_command.Kind.Stamped ? "no fresh read" : "no line")} for {_periods.Quiet.TotalSeconds:0} s")
                : string.Create(CultureInfo.InvariantCulture, $"wrote no first line within {_periods.FirstLine.TotalSeconds:0} s");
            child.Ended = _time.GetTimestamp();
            Forget(child);
            _ending.Add(child);
        }
    }

    // An ended child is a death once it exited, of the kind its exit code says, whichever ending came first.
    private void Ended()
    {
        foreach (var child in _ending.ToList())
        {
            if (child.Process.Exit is { } code)
            {
                _ending.Remove(child);
                Died(child, code);
            }
            else if (!child.SaidThere && _time.GetElapsedTime(child.Ended) >= _periods.StillThere)
            {
                child.SaidThere = true;
                _logs.Warn(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {Name} process {child.Process.Id} is still there {_periods.StillThere.TotalSeconds:0} s after it was ended, as a call it waits on, "
                        + $"as a driver's, has not returned; the next starts once it exits."));
            }
        }
    }

    private void Died(HostedChild child, int code)
    {
        Forget(child);
        _rests.Died(fault: !ChildExits.IsSilence(code));
        child.Process.Dispose();
        child.First.TrySetResult();
        var how = child.How is { } ended
            ? string.Create(CultureInfo.InvariantCulture, $"{ended}, so it was ended with exit code 0x{code:X8}")
            : string.Create(CultureInfo.InvariantCulture, $"ended with exit code 0x{code:X8}");
        _logs.Warn(string.Create(
            CultureInfo.InvariantCulture,
            $"The {Name} process {child.Process.Id} {how}. Windows' Application log names the module of a fault. "
                + $"The next starts in {_rests.Left.TotalSeconds:0} s; the other devices are read meanwhile."));
    }

    private void Forget(HostedChild child)
    {
        if (child == _read)
        {
            _read = null;
        }
        else if (child == _starting)
        {
            _starting = null;
        }
    }

    // A replaced child exits at its next line, as its pipe is closed; one that does not is ended.
    private void Retire(HostedChild? child)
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

    // On the child's own thread: a line of one replaced, ended or dead since is not read.
    private void Heard(IChild process, ChildLine line)
    {
        lock (_lock)
        {
            if (Of(process) is not { } child)
            {
                return;
            }

            var heard = ChildLines.Heard(line, _time.GetTimestamp());
            child.Silence.Line(heard);
            if (!child.Heard)
            {
                First(child);
            }

            _last = heard;
            _rests.Read();
            if (line.Successor && !child.Asked && _periods.Rescan is not null)
            {
                child.Asked = true;
                _rests.Asked();
            }

            Refused(child, line);
            Say(child, line);
        }
    }

    private HostedChild? Of(IChild process) => _read?.Process == process ? _read : _starting?.Process == process ? _starting : null;

    // On the child's own thread, as a line too long for its kind's cap is dropped: once a child, as it counts as silence.
    private void Dropped(IChild process)
    {
        lock (_lock)
        {
            if (Of(process) is { SaidDropped: false } child)
            {
                child.SaidDropped = true;
                _logs.Warn(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {Name} process {process.Id} wrote a line longer than {_command.Kind.MaxLength / 1024} KB, which is not read; "
                        + $"until it writes a shorter one it counts as silent."));
            }
        }
    }

    // A pinned read left at 15 is one a game's thread starves (docs/adr/0029-a-pinned-update-outranks-any-game.md).
    private void Refused(HostedChild child, ChildLine line)
    {
        if (line.Joined == MmcssJoin.Refused && !child.SaidRefused)
        {
            child.SaidRefused = true;
            _logs.Warn(string.Create(
                CultureInfo.InvariantCulture,
                $"The {Name} process {child.Process.Id} could not join MMCSS's \"Pro Audio\" class, so a game's thread may starve its reads."));
        }
    }

    // The first line makes a starting child the one read, and closes the pipe of the one it replaces.
    private void First(HostedChild child)
    {
        child.Heard = true;
        var took = _time.GetElapsedTime(child.Started);
        if (took > _periods.FirstWait)
        {
            _logs.Warn(string.Create(
                CultureInfo.InvariantCulture,
                $"The {Name} process {child.Process.Id} wrote its first line {took.TotalSeconds:0.0} s after it started, "
                    + $"later than the {_periods.FirstWait.TotalSeconds:0} s a first read waits for it."));
        }

        Retire(_read);
        (_read, _starting) = (child, null);
        child.First.TrySetResult();
    }

    // Only a device the host took, by the name its sensors go out under: the child names its own devices, so it is held to
    // a few entries a minute, each cut short.
    private void Say(HostedChild child, ChildLine line)
    {
        if (line.Slow.Count == 0)
        {
            return;
        }

        var kept = ChildLines.Take(line, _command.Kind, _own, _time.GetTimestamp(), _time).Select(sensor => sensor.Hardware).ToHashSet(StringComparer.Ordinal);
        foreach (var slow in line.Slow.Where(slow => kept.Contains(slow.Name)))
        {
            if (_time.GetElapsedTime(child.SaidSince) >= TimeSpan.FromMinutes(1))
            {
                (child.SaidSince, child.Said) = (_time.GetTimestamp(), 0);
            }

            if (child.Said++ < SaidPerMinute)
            {
                _logs.Slow(Cut(slow.Name), TimeSpan.FromSeconds(slow.Seconds), slow.Failed is { } failed ? Cut(failed) : null);
            }
        }
    }

    private static string Cut(string said) => said.Length > 200 ? said[..200] : said;
}
