using System.Buffers;
using System.ComponentModel;
using System.Globalization;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// The GPUs' coolers (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md), one writer at a time. Each
/// line to a child is numbered, and each of its lines says the last it read, so the host knows what it may hold before it
/// says so. A replaced child that holds one is told to keep them as they are, and its pipe closes only once it says it did,
/// so its exit gives nothing back; its successor gets no line until it exited, then adopts them. A child that dies, or is
/// ended, holding one leaves it in its manual mode, which NVIDIA's outlives the process in: a give-back child starts at once,
/// past any rest, with no other child left to write, hands every NVIDIA cooler it opens, and the AMD ones it is told, to
/// its card, and exits, after which the rest holds. One that dies too leaves them to the next child, after the rest, which adopts them the same way.
/// </summary>
internal sealed partial class ChildHost
{
    // How long a stop waits for a child to hand its coolers back as its pipe breaks.
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);

    private readonly ChildStart? _giveBack;

    // Coolers another child left in their manual mode, which the child read takes with the next line it is sent, and
    // those of them the last line to it carried, which it took once a line of its says it read that one.
    private readonly HashSet<string> _adopt = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _adoptSent = [];
    private (HostedChild Child, long Seq)? _adoptLine;

    // A dead child's coolers, which a give-back child hands back; and those it did, until a child reads again.
    private readonly HashSet<string> _toGiveBack = new(StringComparer.Ordinal);
    private readonly HashSet<string> _givenBack = new(StringComparer.Ordinal);

    // Retired children that may hold coolers no successor adopts: one that exits other than on its own gave none back.
    private readonly Dictionary<IChild, IReadOnlyList<string>> _retiredHolding = [];

    private IReadOnlyDictionary<string, double> _duties = new Dictionary<string, double>(StringComparer.Ordinal);
    private long _seq;
    private bool _sendWaiting;
    private HostedChild? _keeping;
    private IChild? _keptBy;
    private HostedChild? _givingBack;

    // A run of the service that ended with fans.json unread held coolers it cannot name: every one goes back, AMD's too.
    private bool _giveBackAll;

    // Every cooler adopted since, where none could be named: an AMD card's, through ADLX or Overdrive 5, may be offered only
    // once ADLX answers, as at the next sign-in, and those first offered then are adopted too, and no later one.
    private HashSet<string>? _everyCooler;

    /// <summary>
    /// The coolers the child read offers (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md); none
    /// while it has not stopped the library's NVIDIA loop, which would set NVAPI's coolers beside it.
    /// </summary>
    public IReadOnlyList<CoolerOffer> Coolers
    {
        get
        {
            var stopped = NvidiaLoopStopped;
            lock (_lock)
            {
                return stopped && _read is not null && _last?.Coolers is { } coolers ? coolers : [];
            }
        }
    }

    public bool Holds(string control)
    {
        lock (_lock)
        {
            if (_giveBackAll || _toGiveBack.Contains(control) || _adopt.Contains(control)
                || _ending.Exists(child => child.Manual.Contains(control, StringComparer.Ordinal)))
            {
                return true;
            }

            return !_givenBack.Contains(control) && (_read is null || _read.Manual.Contains(control, StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// To the child read alone, and only once no other may still write: a replaced one's successor gets the duties once it
    /// exited, with the coolers it kept to adopt.
    /// </summary>
    public void Send(IReadOnlyDictionary<string, double> duties)
    {
        lock (_lock)
        {
            _duties = duties;
            if (Waits)
            {
                _sendWaiting = true;
            }
            else
            {
                SendTo();
            }
        }
    }

    /// <summary>
    /// The coolers a run of the service that ended marked held: a give-back child hands them back at once, past any rest, or
    /// the child read adopts them.
    /// </summary>
    public void GiveBack(IReadOnlyCollection<string> controls)
    {
        lock (_lock)
        {
            if (_read is not null)
            {
                _adopt.UnionWith(controls);
                return;
            }

            _toGiveBack.UnionWith(controls);
            GiveBackNow();
        }
    }

    /// <summary>
    /// Every cooler, as a run of the service that ended with fans.json unread may have held any: the child read adopts them
    /// as it offers them once a line woke ADLX in it, which one is sent for.
    /// </summary>
    public void GiveEveryCoolerBack()
    {
        lock (_lock)
        {
            _giveBackAll = true;
            if (_read is not null)
            {
                _sendWaiting = true;
                return;
            }

            GiveBackNow();
        }
    }

    // Whether no line may go to the child read yet: a replaced child still keeps its coolers, or one ended holding some has not
    // exited, and may still be inside a driver's call that sets one.
    private bool Waits => _keeping is not null || _keptBy is not null || _ending.Exists(child => child.Manual.Any());

    // The host's death is its child's too: the rest holds after the give-back.
    private void GiveBackNow()
    {
        _rests.Died(fault: false);
        _ticks ??= _time.CreateTimer(_ => Ticked(), null, _periods.Tick, _periods.Tick);
        StartGivingBack();
    }

    private void SendTo()
    {
        if (_read is not { } child)
        {
            return;
        }

        var seq = ++_seq;
        var line = new ArrayBufferWriter<byte>();
        CoolerLines.WriteLine(Tuned(new CoolerLine(_duties) { Adopt = [.. _adopt], Seq = seq }), line);
        child.Unheard.Add((seq, [.. _duties.Keys, .. _adopt]));
        if (_adopt.Count > 0)
        {
            (_adoptSent, _adoptLine) = ([.. _adopt], (child, seq));
        }

        child.Process.Send(line.WrittenSpan);
    }

    // The first line of a new child: the one it replaces keeps its coolers for it, or, holding none, leaves.
    private void Replace(HostedChild? old)
    {
        _givenBack.Clear();
        if (old is null || !old.Manual.Any())
        {
            Retire(old);
            return;
        }

        var line = new ArrayBufferWriter<byte>();
        CoolerLines.WriteLine(new CoolerLine(new Dictionary<string, double>()) { Keep = true, Seq = ++_seq }, line);
        old.Process.Send(line.WrittenSpan);
        old.Ended = _time.GetTimestamp();
        _adopt.UnionWith(old.Manual);
        _keeping = old;
    }

    // A line of a child the host no longer reads, but for its coolers: whether it was one.
    private bool CoolersHeard(IChild process, ChildLine line)
    {
        if (_keeping?.Process == process)
        {
            if (line.Kept)
            {
                Kept();
            }

            return true;
        }

        if (_givingBack?.Process != process)
        {
            return false;
        }

        if (!_givingBack.Heard)
        {
            _givingBack.Heard = true;
            var sent = new ArrayBufferWriter<byte>();
            var giveBack = new CoolerLine(new Dictionary<string, double>()) { Adopt = [.. _toGiveBack], All = _giveBackAll, Seq = ++_seq };
            CoolerLines.WriteLine(Tuned(giveBack), sent);
            process.Send(sent.WrittenSpan);
        }

        return true;
    }

    // Each line of the child read tells what it holds once it read the lines it says it did; once it read the one that
    // gave it coolers to adopt, it holds those itself. Every cooler, where no file told which were held, is adopted as offered
    // once a line woke ADLX in the child, so an AMD card goes to the one that tunes it.
    private void Holding(HostedChild child, ChildLine line)
    {
        child.Holding = line.Holding ?? [];
        child.Unheard.RemoveAll(sent => sent.Seq <= line.HeardLine);
        if (_adoptLine is { } adopted && adopted.Child == child && line.HeardLine >= adopted.Seq)
        {
            _adopt.ExceptWith(_adoptSent);
            (_adoptSent, _adoptLine) = ([], null);
        }

        if (_giveBackAll && child == _read && line.HeardLine == 0)
        {
            _sendWaiting = true;
        }
        else if (_giveBackAll && child == _read && line.Coolers is { } coolers)
        {
            _everyCooler = new HashSet<string>(coolers.Select(cooler => cooler.Control), StringComparer.Ordinal);
            _adopt.UnionWith(_everyCooler);
            _giveBackAll = false;
        }
        else if (_everyCooler is { } every && child == _read && line.Coolers is { } later)
        {
            var late = later.Select(cooler => cooler.Control).Where(every.Add).ToList();
            _adopt.UnionWith(late);
            _everyCooler = late.Count > 0 ? null : every;
        }
    }

    // The replaced child said it kept its coolers: its pipe closes, and its successor writes once it exited.
    private void Kept()
    {
        _keptBy = _keeping!.Process;
        Retire(_keeping);
        _keeping = null;
    }

    // Each tick: a replaced child that does not say it kept its coolers is retired all the same, as it then hands them back as
    // its pipe breaks; once it exited, its successor gets its line; and coolers to adopt go to the child read on their own.
    private void Handing()
    {
        if (_keeping is { } keeping && (keeping.Process.Exit is not null || _time.GetElapsedTime(keeping.Ended) >= _periods.Retire))
        {
            Kept();
        }

        if (_keptBy is { } kept && (!_retiring.Exists(each => each.Child == kept) || kept.Exit is not null))
        {
            (_keptBy, _sendWaiting) = (null, true);
        }

        if (!Waits && _read is { } read
            && (_sendWaiting || (_adopt.Count > 0 && (_adoptLine?.Child != read || !_adopt.IsSubsetOf(_adoptSent)))))
        {
            _sendWaiting = false;
            SendTo();
        }

        GivingBack();
    }

    // A child that died with coolers in their manual mode, as one ended or crashed; one that left of its own gave them back.
    // A successor already read, which got no line while it was ending, adopts them; otherwise no other child writes while
    // the give-back child runs: one starting is ended first.
    private void DiedHolding(HostedChild child, int code)
    {
        if (!child.Manual.Any() || code == 0 || code == ChildExits.Unheard)
        {
            return;
        }

        if (_read is not null)
        {
            _adopt.UnionWith(child.Manual);
            return;
        }

        if (_starting is { } starting)
        {
            starting.Process.Kill();
            Retire(starting);
            _starting = null;
        }

        _toGiveBack.UnionWith(child.Manual);
        StartGivingBack();
    }

    // A child retired with coolers no successor adopts, as one no one reads any more.
    private void Retiring(HostedChild child)
    {
        if (child != _keeping && child.Manual.Any())
        {
            _retiredHolding[child.Process] = [.. child.Manual];
        }
    }

    private void RetiredExited(IChild child, int code)
    {
        if (_retiredHolding.Remove(child, out var held) && code != 0 && code != ChildExits.Unheard)
        {
            _toGiveBack.UnionWith(held);
            StartGivingBack();
        }
    }

    private void StartGivingBack()
    {
        if (_giveBack is null || _givingBack is not null || (_toGiveBack.Count == 0 && !_giveBackAll))
        {
            return;
        }

        try
        {
            var silence = new ChildSilence(_time, _command.Kind, _periods.FirstLine, _periods.Quiet);
            _givingBack = new HostedChild(_giveBack(Heard, Dropped), silence, _time.GetTimestamp());
            _logs.Tell(string.Create(CultureInfo.InvariantCulture, $"The GPUs' give-back process {_givingBack.Process.Id} started."));
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            _logs.Warn(string.Create(CultureInfo.InvariantCulture, $"The GPUs' give-back process could not start ({ex.Message})."));
        }
    }

    // A give-back child that exits with 0 handed back the coolers it was to; one that dies, never says it opened, or says a
    // card ADLX tunes did not read back what went back, leaves them to the next child, after the rest.
    private void GivingBack()
    {
        if (_givingBack is not { } child)
        {
            return;
        }

        if (child.Process.Exit is { } code)
        {
            if (code == 0 && child.Heard)
            {
                _givenBack.UnionWith(_toGiveBack);
                _toGiveBack.Clear();
                _giveBackAll = false;
            }
            else
            {
                _rests.Died(fault: true);
                _logs.Warn(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The GPUs' give-back process {child.Process.Id} ended with exit code 0x{code:X8}, "
                    + $"so the next GPUs' process hands back {(_giveBackAll ? "every cooler" : string.Join(", ", _toGiveBack))}."));
            }

            child.Process.Dispose();
            _givingBack = null;
        }
        else if (_time.GetElapsedTime(child.Started) >= _periods.FirstLine + GpuCoolers.Silence)
        {
            child.Process.Kill();
        }
    }

    // A stop: each child that holds a cooler hands it back as its pipe breaks, before the host ends it.
    private void LetHoldersGo()
    {
        var holders = new[] { _read }.OfType<HostedChild>().Where(child => child.Manual.Any()).Select(child => child.Process).ToList();
        foreach (var child in holders)
        {
            child.Close();
        }

        foreach (var child in holders)
        {
            child.Exited(StopWait);
        }
    }

    private void AdoptLeft()
    {
        _adopt.UnionWith(_toGiveBack);
        _toGiveBack.Clear();
    }
}
