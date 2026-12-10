using System.Buffers;
using System.ComponentModel;
using System.Globalization;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// The GPUs' coolers (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md), one writer at a time. A
/// replaced child that holds one is told to keep them as they are, and its pipe closes only once it says it did, so its
/// exit gives nothing back; its successor gets no duty until it exited, then adopts them. A child that dies holding one
/// leaves it in its manual mode, which NVIDIA's outlives the process in: a give-back child starts at once, past any rest,
/// adopts them with no duty, which hands them to their card, and exits, after which the rest holds. One that dies too
/// leaves them to the next child, after the rest, which adopts them the same way.
/// </summary>
internal sealed partial class ChildHost
{
    // How long a stop waits for a child to hand its coolers back as its pipe breaks.
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);

    private readonly ChildStart? _giveBack;

    // Coolers another child left in their manual mode, which the child read takes with the next line it is sent.
    private readonly HashSet<string> _adopt = new(StringComparer.Ordinal);

    // A dead child's coolers, which a give-back child hands back; and those it did, until a child reads again.
    private readonly HashSet<string> _toGiveBack = new(StringComparer.Ordinal);
    private readonly HashSet<string> _givenBack = new(StringComparer.Ordinal);

    private HostedChild? _keeping;
    private IChild? _keptBy;
    private HostedChild? _givingBack;
    private IReadOnlyList<string> _giving = [];
    private IReadOnlyDictionary<string, double>? _pending;
    private bool _adoptSent;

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
            if (_toGiveBack.Contains(control) || _adopt.Contains(control))
            {
                return true;
            }

            return !_givenBack.Contains(control) && (_read is null || _read.Holding.Contains(control, StringComparer.Ordinal));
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
            if (_keeping is not null || _keptBy is not null)
            {
                _pending = duties;
                return;
            }

            SendTo(duties);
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

            // The host's death is its child's too: the rest holds after the give-back.
            _rests.Died(fault: false);
            _toGiveBack.UnionWith(controls);
            _ticks ??= _time.CreateTimer(_ => Ticked(), null, Tick, Tick);
            StartGivingBack();
        }
    }

    private void SendTo(IReadOnlyDictionary<string, double> duties)
    {
        var line = new ArrayBufferWriter<byte>();
        CoolerLines.WriteLine(new CoolerLine(duties) { Adopt = [.. _adopt] }, line);
        _adoptSent |= _adopt.Count > 0;
        if (_read is { } child)
        {
            child.Sent = [.. duties.Keys];
            child.Process.Send(line.WrittenSpan);
        }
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
        CoolerLines.WriteLine(new CoolerLine(new Dictionary<string, double>()) { Keep = true }, line);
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
            _giving = [.. _toGiveBack];
            var sent = new ArrayBufferWriter<byte>();
            CoolerLines.WriteLine(new CoolerLine(new Dictionary<string, double>()) { Adopt = _giving }, sent);
            process.Send(sent.WrittenSpan);
        }

        return true;
    }

    // Each line of the child read tells what it holds; once one came after it was sent what to adopt, it holds those itself.
    private void Holding(HostedChild child, ChildLine line)
    {
        child.Holding = line.Holding ?? [];
        if (_adoptSent && child == _read)
        {
            _adopt.Clear();
            _adoptSent = false;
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
    // its pipe breaks; and once it exited, its successor gets the duties held back meanwhile.
    private void Handing()
    {
        if (_keeping is { } keeping && (keeping.Process.Exit is not null || _time.GetElapsedTime(keeping.Ended) >= _periods.Retire))
        {
            Kept();
        }

        if (_keptBy is { } kept && (!_retiring.Exists(each => each.Child == kept) || kept.Exit is not null))
        {
            _keptBy = null;
            SendTo(_pending ?? new Dictionary<string, double>());
            _pending = null;
        }

        GivingBack();
    }

    // A child that died with coolers in their manual mode, as one ended or crashed; one that left of its own gave them back.
    private void DiedHolding(HostedChild child, int code)
    {
        if (child.Manual.Any() && code != 0 && code != ChildExits.Unheard)
        {
            _toGiveBack.UnionWith(child.Manual);
            StartGivingBack();
        }
    }

    private void StartGivingBack()
    {
        if (_giveBack is null || _givingBack is not null || _toGiveBack.Count == 0)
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

    // A give-back child that exits of its own handed back what it was sent; one that dies, or never says it opened, leaves
    // them to the next child, after the rest.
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
                _givenBack.UnionWith(_giving);
                _toGiveBack.ExceptWith(_giving);
            }
            else
            {
                _rests.Died(fault: true);
                _logs.Warn(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The GPUs' give-back process {child.Process.Id} ended with exit code 0x{code:X8}, "
                    + $"so the next GPUs' process hands back {string.Join(", ", _toGiveBack)}."));
            }

            child.Process.Dispose();
            (_givingBack, _giving) = (null, []);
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

    // The next child after a give-back child died adopts what it left.
    private void AdoptLeft()
    {
        _adopt.UnionWith(_toGiveBack);
        _toGiveBack.Clear();
    }
}
