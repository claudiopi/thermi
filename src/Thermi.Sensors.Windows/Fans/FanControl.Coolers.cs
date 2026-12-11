using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus.Adlx;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// The GPUs' coolers (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): the rules run them as a
/// board's fans, NVIDIA's with no calibration, AMD's once one saw their fan follow, with the driver's minimum as their
/// floor, and each is marked in <c>fans.json</c> before its first duty; but the GPUs' child sets them, which is sent a line
/// each second while fan control is on, which wakes ADLX, or a cooler is held, with every held cooler's duty, and after one
/// went back until the child no longer holds it. Its way back, which the child takes for a cooler a line leaves out, and
/// for every one once the host is silent for 5 s, is its card's own mode, or for a card ADLX tunes the curve and Zero RPM
/// state its mark found (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md); its mark is cleared once the child's line no
/// longer holds it.
/// </summary>
internal sealed partial class FanControl
{
    // Held coolers, by control, with the duty each was last sent.
    private readonly Dictionary<string, double> _coolers = new(StringComparer.Ordinal);
    // Coolers sent back to their card whose marks wait for the child to say so, with why each went back.
    private readonly Dictionary<string, string> _unmarked = new(StringComparer.Ordinal);
    private IReadOnlyList<CoolerOffer> _coolerOffers = [];

    // Cards ADLX tunes the person just said yes to, those whose next line is their first write since, and those another
    // program took. A yes lets one reset through, never a later hold's: automatic tuning on again is another program's.
    private readonly HashSet<string> _agreedNow = new(StringComparer.Ordinal);
    private readonly HashSet<string> _resetNext = new(StringComparer.Ordinal);
    private readonly HashSet<string> _takenCards = new(StringComparer.Ordinal);

    // Whether a cooler went back since the child was last told, which it learns from the next line.
    private bool _coolerBack;

    private const string NobodySignedIn = "nobody is signed in at the PC";

    // 1 from the last sign-out until a sign-in, which Windows tells on a thread of its own.
    private int _signedOut;

    // Each step runs the coolers the child offered as it began, once a line woke ADLX in it, and the door takes a choice for
    // one it offers now; one held that no child offers now, as its child died, still runs, so the rules find its card reading
    // nothing and send it back; and one a calibration checks, as only the calibration's duty sets it.
    private IEnumerable<FanSetup> CoolerSetups(bool on, bool full)
    {
        var calibrating = _calibrations.Current?.Control;
        IReadOnlyList<CoolerOffer> settled = parts.Coolers?.Settled == true ? parts.Coolers.Coolers : [];
        List<CoolerOffer> offered = [.. settled.Where(cooler => cooler.Control == calibrating || CoolerOffer(cooler).Offered)];
        var gone = _coolerOffers.Where(cooler => _coolers.ContainsKey(cooler.Control) && !offered.Exists(each => each.Control == cooler.Control));
        _coolerOffers = [.. offered, .. gone];
        return _coolerOffers.Where(cooler => cooler.Control != calibrating).Select(cooler =>
        {
            var entry = _file.Find(cooler.Control) ?? new FanEntry(cooler.Control);
            var mayHold = !cooler.AsksYes || (entry.Agreed && !SignedOut);
            return FanSetup.Of(entry, on && mayHold, null, null, full, CoolerFloor(cooler, entry)) with
            {
                Written = _coolers.ContainsKey(cooler.Control),
            };
        });
    }

    /// <summary>
    /// Whether anyone is signed in at the PC, which ADLX answers only while someone is: from the last sign-out no card it
    /// tunes is held, so the next step gives each back while ADLX may still answer, until a sign-in.
    /// </summary>
    public void SignedIn(bool anyone)
    {
        if (Interlocked.Exchange(ref _signedOut, anyone ? 0 : 1) != (anyone ? 0 : 1))
        {
            parts.Log.SignedIn(anyone);
        }
    }

    private bool SignedOut => Volatile.Read(ref _signedOut) == 1;

    private List<CoolerOffer> OfferedCoolers() => [.. (parts.Coolers?.Coolers ?? []).Where(cooler => CoolerOffer(cooler).Offered)];

    // A cooler whose duty has to read back, as AMD's through Overdrive 5, is offered once a calibration saw its fan follow on
    // the card it is on now, and asks for one where none checked it yet; a card ADLX tunes reads its curve back itself.
    private FanOffer CoolerOffer(CoolerOffer cooler)
    {
        var offer = FanChips.Default.Offer(new FanChip(HostOs.Windows, cooler.Kind, cooler.Name)
        {
            Library = parts.Library,
            ReadBack = cooler.AsksYes ? true
                : _file.Find(cooler.Control)?.Calibration is not { } checkedOn ? null
                : checkedOn.Fan is not null && Volatile.Read(ref _shown) is { } shown && !checkedOn.Outdated(shown, checkedOn.Board),
        });

        // An AMD card a calibration saw ignore Overdrive 5 is one ADLX would set, but for a driver older than ADLX 1.4.
        return offer.Refusal == FanRefusal.IgnoresItsDuty && cooler.Kind == AdlxCoolers.Kind && parts.Coolers?.AdlxTooOld == true
            && _file.Find(cooler.Control)?.Calibration is { Fan: null }
            ? new FanOffer(FanRefusal.AdlxTooOld)
            : offer;
    }

    private IEnumerable<string> UncheckedCoolers() =>
        (parts.Coolers?.Coolers ?? []).Where(cooler => CoolerOffer(cooler).Refusal == FanRefusal.IgnoresItsDuty).Select(cooler => cooler.Control);

    private bool IsCooler(string control) =>
        _coolers.ContainsKey(control) || _coolerOffers.Concat(parts.Coolers?.Coolers ?? []).Any(cooler => cooler.Control == control);

    private void ApplyCooler(FanDecision decision)
    {
        Judged(decision);
        if (decision.Duty is not { } duty)
        {
            var signedOut = _on && SignedOut && _coolerOffers.Any(cooler => cooler is { AsksYes: true } && cooler.Control == decision.Control);
            CoolerBack(decision.Control, signedOut ? NobodySignedIn : _rules.Why(decision));
        }
        else if (_coolers.ContainsKey(decision.Control) || HoldCooler(decision))
        {
            _coolers[decision.Control] = duty;
            _unmarked.Remove(decision.Control);
        }
    }

    private bool HoldCooler(FanDecision decision)
    {
        var offer = _coolerOffers.FirstOrDefault(cooler => cooler.Control == decision.Control);
        if (offer is { AsksYes: true, Found: null } || !MarkHeld(decision, offer is { AsksYes: true } ? offer.Found : null))
        {
            return false;
        }

        if (_agreedNow.Remove(decision.Control))
        {
            _resetNext.Add(decision.Control);
        }

        return true;
    }

    private void CoolerBack(string control, string why)
    {
        if (_coolers.Remove(control))
        {
            _unmarked[control] = why;
            _coolerBack = true;
            _agreedNow.Remove(control);
        }
    }

    private void GiveCoolersBack(string why)
    {
        foreach (var control in _coolers.Keys.ToList())
        {
            CoolerBack(control, why);
        }

        SendCoolers();
        Counted();
    }

    // Each second while fan control is on or a cooler is held, whatever else the step does: the first line wakes ADLX in the
    // child, so what it tunes is known before a curve, and the child's dead-man switch counts on the lines.
    private void SendCoolers()
    {
        if (parts.Coolers is not { } coolers)
        {
            return;
        }

        CardsTaken(coolers);
        var find = Finding();
        coolers.Tune(FoundCards(), [.. _resetNext], find, OverdriveMarks());
        _resetNext.Clear();
        if (_on || _coolers.Count > 0 || _coolerBack || _unmarked.Count > 0 || find.Count > 0)
        {
            coolers.Send(new Dictionary<string, double>(_coolers, StringComparer.Ordinal));
            _coolerBack = false;
        }

        Unmark(coolers);
    }

    // A card another program set the curve of goes back as it stands, its yes taken back, so its next curve asks again.
    private void CardsTaken(IGpuCoolers coolers)
    {
        foreach (var control in coolers.Taken.Where(control => _file.Find(control)?.Agreed == true).ToList())
        {
            CoolerBack(control, FanRules.Why(FanState.Taken));
            _takenCards.Add(control);
            _file = _file.Agreed(control, yes: false);
            Save();
        }
    }

    private void Agreed(string control)
    {
        if (!_coolers.ContainsKey(control) && OfferedCoolers().Exists(cooler => cooler is { AsksYes: true } && cooler.Control == control))
        {
            _takenCards.Remove(control);
            _agreedNow.Add(control);
            _file = _file.Agreed(control, yes: true);
            Save();
        }
    }

    // A cooler marked without a card's found state was held through Overdrive 5, or NVAPI: the host holds a card ADLX tunes
    // only with it.
    private HashSet<string> OverdriveMarks() =>
        [.. _file.Fans.Where(fan => fan.Held is { Card: null }).Select(fan => fan.Control)];

    private Dictionary<string, CardFans> FoundCards() =>
        _file.Fans.Where(fan => CardFans.IsComplete(fan.Held?.Card)).ToDictionary(fan => fan.Control, fan => fan.Held!.Card!, StringComparer.Ordinal);

    // The cards the person said yes to that may be held soon, whose found state the child then reads, and no other.
    private List<string> Finding() =>
        _on ? [.. _file.Fans.Where(fan => fan.Agreed && !_coolers.ContainsKey(fan.Control)).Select(fan => fan.Control)] : [];

    // A cooler's mark goes only once the child's line says it went back, so a child or a host that dies first leaves it marked.
    private void Unmark(IGpuCoolers coolers)
    {
        foreach (var (control, why) in _unmarked.Where(each => !coolers.Holds(each.Key)).ToList())
        {
            _unmarked.Remove(control);
            _file = _file.GivenBack(control);
            Save();
            parts.Log.GaveCoolerBack(control, why);
        }
    }

    // A cooler no calibration checked yet shows as a board's fan waiting for one, which the page asks for; any other, with
    // the floor it is held at.
    private FanViewFan ViewedCooler(CoolerOffer cooler)
    {
        var entry = _file.Find(cooler.Control);
        var pending = CoolerOffer(cooler) is { Refusal: FanRefusal.IgnoresItsDuty } && entry?.Calibration is null;
        var offer = pending ? new FanOffer(null) : CoolerOffer(cooler);
        var state = _takenCards.Contains(cooler.Control) ? FanState.Taken : _states.GetValueOrDefault(cooler.Control, FanState.Auto);
        var viewed = FanViewFan.Of(cooler.Control, cooler.Name, entry, offer, _shown, state) with
        {
            Ask = cooler.AsksYes && entry?.Agreed != true ? cooler.Factory ? FanAsk.Factory : FanAsk.Custom : null,
        };
        return pending ? viewed : viewed with { Floor = CoolerFloor(cooler, entry) };
    }

    // A checked cooler's floor is its calibration's too, as a board fan's, since Overdrive 5's minimum may be none.
    private static double CoolerFloor(CoolerOffer cooler, FanEntry? entry) =>
        entry?.Calibration is { } checkedOn ? Math.Max(cooler.Minimum, FanCurves.Floor(checkedOn)) : cooler.Minimum;
}

/// <summary>
/// The GPUs' coolers as the host reaches them, through the GPUs' child: its <see cref="Children.ChildHost"/>, or in tests
/// one over fake cards.
/// </summary>
internal interface IGpuCoolers
{
    /// <summary>The coolers the child now read says it can set; none while it has not stopped the library's NVIDIA loop.</summary>
    IReadOnlyList<CoolerOffer> Coolers { get; }

    /// <summary>
    /// Whether <see cref="Coolers"/> come after a line of the host's woke ADLX in the child: before, an AMD card ADLX may tune
    /// waits for its calibration as Overdrive 5's, and is neither calibrated nor held.
    /// </summary>
    bool Settled { get; }

    /// <summary>Tells the child every held cooler's duty: one it holds that is not among them goes back to its card's own mode.</summary>
    void Send(IReadOnlyDictionary<string, double> duties);

    /// <summary>Whether the child may still hold a cooler: its last line says so, or no child is read to say otherwise.</summary>
    bool Holds(string control);

    /// <summary>Hands back the coolers a run that ended marked held, at once, past any rest of the GPUs' child.</summary>
    void GiveBack(IReadOnlyCollection<string> controls);

    /// <summary>Hands back every cooler, as a run that ended with <c>fans.json</c> unread may have held any.</summary>
    void GiveEveryCoolerBack();

    /// <summary>
    /// The cards ADLX tunes the child now read let go of, writing nothing, as another program set their curve
    /// (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md).
    /// </summary>
    IReadOnlyList<string> Taken { get; }

    /// <summary>Whether the driver's ADLX is older than 1.4, so an AMD card Overdrive 5 cannot set waits for a driver's update.</summary>
    bool AdlxTooOld { get; }

    /// <summary>
    /// Each marked card ADLX tunes's curve and Zero RPM state as found, which its way back writes; the cards whose next line
    /// is their first write after the person's yes, which may reset AMD Software's tuning to factory once; and the cards
    /// that may be held soon, whose found state the child reads; and the coolers marked as held through Overdrive 5, which
    /// ADLX never takes from the child they are handed to.
    /// </summary>
    void Tune(IReadOnlyDictionary<string, CardFans> found, IReadOnlyCollection<string> reset, IReadOnlyList<string> find, IReadOnlySet<string> overdrive);
}
