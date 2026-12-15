using System.ComponentModel;
using System.Globalization;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Fans;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// The host's side of one kind of child, the GPUs' (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md) or the
/// CPU's (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md). A child starts with the host's first read after it had
/// none, and the GPUs' is replaced, without a second's blank, when it asks for a successor or the rescan comes due: the
/// next starts, and once its first line came, the old one's pipe closes, or, holding a GPU's cooler, once it said it keeps
/// it for its successor. One that exits is a death; one that falls silent
/// is ended, and is a death once it exited, logged with its exit code; the next starts only then, once
/// <see cref="ChildRests"/> allows, while its last values age out. Each second a tick of the host's own counts the
/// silences, ends a replaced child that has not exited, and every child a minute after the host's last read.
/// </summary>
internal sealed partial class ChildHost : IGpuCoolers, IDisposable
{
    private const int SaidPerMinute = 10;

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
    private TaskCompletionSource? _awaited;
    private ChildLine? _last;
    private IReadOnlySet<string> _own = new HashSet<string>();
    private long _lastRead;
    private int _reads;
    private ITimer? _ticks;
    private bool _disposed;

    // giveBack starts the GPUs' give-back child; none for the CPU's host.
    public ChildHost(TimeProvider time, ChildCommand command, ChildStart start, ChildLogs logs, ChildStart? giveBack = null)
    {
        (_time, _command, _start, _periods, _logs, _giveBack) = (time, command, start, command.Periods, logs, giveBack);
        _rests = new ChildRests(time, _periods.Rest, command.Kind.SilenceRests);
    }

    private string Name => _command.Name;

    /// <summary>
    /// Whether the GPUs' child heard first since it started stopped the library's NVIDIA loop: thermi offers no GPU fan
    /// control while it did not (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md). False for the CPU's host.
    /// </summary>
    public bool NvidiaLoopStopped
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }

        private set
        {
            lock (_lock)
            {
                field = value;
            }
        }
    }

    /// <summary>
    /// A read begins. The first after none, with no child, none ended still there and no rest holding the next back, starts
    /// one, and the task ends once its first line came, or <see cref="ChildPeriods.FirstWait"/> after its start, while the
    /// host reads its own devices; one that finds the last child retired but still exiting waits as long for the child the
    /// tick starts once it is gone. Any later read waits for nothing: the tick starts a child it lacks. Each read begun is
    /// ended with <see cref="End"/>.
    /// </summary>
    public Task BeginAsync()
    {
        Task? first;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // A retired child that exited since the last tick no longer holds the next back, as the tick that would see it may be late.
            EndRetired();
            var none = _read is null && _starting is null
                && (_ticks is null || (_reads == 0 && _time.GetElapsedTime(_lastRead) >= _periods.Linger));
            _ticks ??= _time.CreateTimer(_ => Ticked(), null, _periods.Tick, _periods.Tick);
            first = !none ? null
                : MayStart ? Start()?.First.Task
                : OnlyRetiring ? (_awaited ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task
                : null;
            _reads++;
        }

        return first is null
            ? Task.CompletedTask
            : first.WaitAsync(_periods.FirstWait, _time)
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
            LetHoldersGo();
            var children = new[] { _read?.Process, _starting?.Process, _keeping?.Process, _givingBack?.Process }
                .Concat(_ending.Select(each => each.Process))
                .Concat(_retiring.Select(each => each.Child));
            foreach (var child in children.OfType<IChild>())
            {
                child.Kill();
                child.Dispose();
            }

            (_read, _starting, _keeping, _givingBack) = (null, null, null, null);
            _ending.Clear();
            _retiring.Clear();
        }
    }

    // A new child pins what the one ended or retired may still be in, as a driver's call, beside it: none starts while one is.
    private bool MayStart => _retiring.Count == 0 && NoneElseHolds;

    // A retired child exits at its next line, soon, so a read may wait for the child that starts once it is gone; a rest,
    // or one ended, holds the next back for longer than a read waits.
    private bool OnlyRetiring => _retiring.Count > 0 && NoneElseHolds;

    private bool NoneElseHolds => _ending.Count == 0 && _givingBack is null && _rests.Left == TimeSpan.Zero;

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
            Handing();
            if (reading && _starting is null && MayStart && (_read is null || Replaced(_read)))
            {
                Start();
            }

            if (!reading && _retiring.Count == 0 && _ending.Count == 0 && _givingBack is null && _keeping is null)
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
        AdoptLeft();
        try
        {
            var silence = new ChildSilence(_time, _command.Kind, _periods.FirstLine, _periods.Quiet);
            _starting = new HostedChild(_start(Heard, Dropped), silence, _time.GetTimestamp());
            if (_awaited is { } awaited)
            {
                _awaited = null;
                _ = _starting.First.Task.ContinueWith(_ => awaited.TrySetResult(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }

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
        DiedHolding(child, code);
        // Ended for a silence that began within its first lines, beside the one it replaced: why is not known, and the next
        // that starts as it exits reads on, so waiting a rest would only blank the GPUs longer.
        var fault = !ChildExits.IsSilence(code);
        var silentAsItTookOver = child.TookOver && child.How is not null && !fault
            && _time.GetElapsedTime(child.Started, child.Ended) <= _periods.Quiet * 2;
        _rests.Died(fault, silentAsItTookOver);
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
            Retiring(child);
            child.Process.Close();
            _retiring.Add((child.Process, _time.GetTimestamp()));
        }
    }

    private void EndRetired()
    {
        foreach (var (child, closed) in _retiring.ToList())
        {
            if (child.Exit is { } code)
            {
                RetiredExited(child, code);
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
            Adlx(line);
            if (CoolersHeard(process, line) || Of(process) is not { } child)
            {
                return;
            }

            var heard = ChildLines.Heard(line, _time.GetTimestamp());
            child.Silence.Line(heard);
            if (!child.Heard)
            {
                First(child);
                Loop(child, line);
            }

            _last = heard;
            Holding(child, line);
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

        child.TookOver = _read is { Asked: false };
        Replace(_read);
        (_read, _starting) = (child, null);
        child.First.TrySetResult();
    }
}
