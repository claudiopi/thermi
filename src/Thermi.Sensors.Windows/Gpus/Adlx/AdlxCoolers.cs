using Microsoft.Extensions.Logging;
using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>
/// The GPUs' child's side of the cards ADLX tunes (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), under
/// <see cref="GpuCoolers"/>' lock. Each duty goes out as the card's curve, never under the safety ramp, Zero RPM off,
/// written only as it changes, and read back after it and on each line while held. Every way out writes back the curve and
/// Zero RPM state the host's lines say were found, or the card's defaults where those are not valid or none were found
/// and Zero RPM is off, never a reset to factory, which only the first write after the person's yes may make; a card that
/// does not read back what went back stays held, tried again on each line. A curve read back unlike the last written, or a
/// write that asks for a reset, is another program's: the card is let go, writing nothing, and said taken until the host
/// stops sending its duty.
/// </summary>
internal sealed partial class AdlxCoolers(IAdlxFans adlx, ILogger logger)
{
    /// <summary>AMD's cards' hardware type, which the allow list judges and whose limit the ramp takes.</summary>
    public const string Kind = "GpuAmd";

    // Held cards, with the curve last written to each: none yet for one adopted, or whose first write did not land.
    private readonly Dictionary<string, CardFans?> _held = new(StringComparer.Ordinal);
    private readonly HashSet<string> _returning = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CardFans> _found = new(StringComparer.Ordinal);
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    // Cards whose way back did not read back, warned of once, until one does.
    private readonly HashSet<string> _notBack = new(StringComparer.Ordinal);
    private HashSet<string> _find = new(StringComparer.Ordinal);

    public bool Any => _held.Count > 0 || _returning.Count > 0;

    public IEnumerable<string> Holding => _held.Keys.Concat(_returning);

    public IReadOnlyList<string> Taken => [.. _taken];

    /// <summary>Whether ADLX tunes the card of this control, which LibreHardwareMonitor's control then never touches.</summary>
    public bool Tunes(string control) => adlx.MayTune(control);

    /// <summary>A line of the host's came: ADLX starts, so what it tunes is known before any cooler is set or given back.</summary>
    public void Wake() => adlx.Wake();

    /// <summary>
    /// Each card as the host is told of it, with what it finds only where the host asked and the card is not held, so a mark
    /// keeps what was there before thermi; a card asked for that does not read is left out until it does.
    /// </summary>
    public IEnumerable<CoolerOffer> Offers()
    {
        foreach (var card in adlx.Cards())
        {
            var offer = new CoolerOffer(card.Control, card.Name, Kind, card.Ranges.MinSpeed) { AsksYes = true };
            if (!_find.Contains(card.Control) || _held.ContainsKey(card.Control))
            {
                yield return offer;
            }
            else if (card.Read() is { Result: AdlxResult.Ok, Fans: { } found } && CardFans.IsComplete(found))
            {
                yield return offer with { Found = found };
            }
        }
    }

    /// <summary>A live child's line: cards to adopt held as they are, each duty set, and each held card it leaves out given back.</summary>
    public void Heard(CoolerLine line)
    {
        Remember(line);
        var cards = adlx.Cards();
        foreach (var control in line.Adopt.Where(control => cards.Any(card => card.Control == control)))
        {
            _held.TryAdd(control, null);
        }

        _taken.RemoveWhere(control => !line.Duties.ContainsKey(control));
        foreach (var card in cards.Where(card => !_taken.Contains(card.Control)))
        {
            if (line.Duties.TryGetValue(card.Control, out var duty))
            {
                if (_returning.Remove(card.Control))
                {
                    _held[card.Control] = null;
                }

                Set(card, duty, line.Reset?.Contains(card.Control) == true);
            }
            else if (_held.Remove(card.Control) || _returning.Contains(card.Control))
            {
                Returned(card);
            }
        }
    }

    public bool GiveBack()
    {
        var held = Holding.ToHashSet(StringComparer.Ordinal);
        Keep();
        var back = true;
        foreach (var card in adlx.Cards().Where(card => held.Contains(card.Control)))
        {
            back &= Restore(card);
        }

        return back;
    }

    /// <summary>A replaced child's: every held card left as it is, for its successor.</summary>
    public void Keep()
    {
        _held.Clear();
        _returning.Clear();
    }

    /// <summary>
    /// A give-back child's: each card the host names back, or every card where no file told which were held. Whether each
    /// read back what was written.
    /// </summary>
    public bool GiveNamedBack(CoolerLine line)
    {
        Remember(line);
        Keep();
        var cards = adlx.Cards();
        var back = true;
        foreach (var card in cards.Where(card => line.All || line.Adopt.Contains(card.Control) || _found.ContainsKey(card.Control)))
        {
            back &= Back(card);
        }

        // A card whose found state the host sent, which ADLX may yet tune but has not answered for, stays marked until it can.
        var waiting = _found.Keys.Where(control => cards.All(card => card.Control != control) && adlx.MayTune(control)).ToList();
        foreach (var control in waiting.Where(_notBack.Add))
        {
            NotBack(logger, control, AdlxResult.Orphan);
        }

        return back && waiting.Count == 0;
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "thermi reset {Control} to its factory tuning, AMD Software's automatic tuning with it, as the person agreed.")]
    private static partial void ResetToFactory(ILogger logger, string control);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Control} answered ADLX_RESET_NEEDED, as AMD Software's automatic tuning is on again: thermi let it go, writing nothing.")]
    private static partial void ResetNeeded(ILogger logger, string control);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Control}'s curve read back unlike thermi's: another program set it, so thermi let it go, writing nothing.")]
    private static partial void ReadBackDiffers(ILogger logger, string control);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Control} did not read back the tuning thermi gave back ({Result}): it stays held, tried again.")]
    private static partial void NotBack(ILogger logger, string control, AdlxResult result);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Control} read back the tuning thermi gave back, at last.")]
    private static partial void BackAtLast(ILogger logger, string control);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Control} got its card's default fan tuning, as no fans.json told what thermi found on it.")]
    private static partial void Defaults(ILogger logger, string control);

    private void Remember(CoolerLine line)
    {
        foreach (var (control, fans) in line.Found ?? new Dictionary<string, CardFans>())
        {
            _found[control] = fans;
        }

        _find = new HashSet<string>(line.Find ?? [], StringComparer.Ordinal);
    }

    // A first write after the person's yes resets the card to factory once, where its automatic tuning refuses any other.
    private void Set(IAdlxCard card, double duty, bool reset)
    {
        var first = !_held.TryGetValue(card.Control, out var last);
        if (first && reset && card.AutoTuning)
        {
            if (card.ResetToFactory() != AdlxResult.Ok)
            {
                return;
            }

            ResetToFactory(logger, card.Control);
        }

        if (last is not null && card.Read() is { Result: AdlxResult.Ok, Fans: var now } && !last.Same(now))
        {
            ReadBackDiffers(logger, card.Control);
            LetGo(card);
            return;
        }

        var curve = FanCurves.CardCurve(duty, Found(card), card.Ranges.MinSpeed, card.Ranges.MaxSpeed, PartLimits.Card(Kind));
        if (!curve.Same(last))
        {
            Write(card, curve, last);
        }
    }

    private void Write(IAdlxCard card, CardFans curve, CardFans? last)
    {
        var written = card.Write(curve);
        if (written == AdlxResult.ResetNeeded)
        {
            ResetNeeded(logger, card.Control);
            LetGo(card);
            return;
        }

        _held[card.Control] = written == AdlxResult.Ok ? curve : last;
        if (written == AdlxResult.Ok && card.Read() is { Result: AdlxResult.Ok, Fans: var back } && !curve.Same(back))
        {
            ReadBackDiffers(logger, card.Control);
            LetGo(card);
        }
    }

    private void LetGo(IAdlxCard card)
    {
        _held.Remove(card.Control);
        _taken.Add(card.Control);
    }

    // A card that did not read back what went back stays held, so its mark stays, and is tried again on the next line.
    private void Returned(IAdlxCard card)
    {
        if (Back(card))
        {
            _returning.Remove(card.Control);
        }
        else
        {
            _returning.Add(card.Control);
        }
    }

    // A card whose automatic tuning came back on runs AMD Software's tuning again, which is back enough.
    private bool Restore(IAdlxCard card)
    {
        var fans = Found(card);
        var written = card.Write(fans);
        var read = written == AdlxResult.Ok ? card.Read() : new CardRead(written, null);
        if (written == AdlxResult.ResetNeeded || (read.Result == AdlxResult.Ok && fans.Same(read.Fans)))
        {
            if (_notBack.Remove(card.Control))
            {
                BackAtLast(logger, card.Control);
            }

            return true;
        }

        if (_notBack.Add(card.Control))
        {
            NotBack(logger, card.Control, read.Result);
        }

        return false;
    }

    // A card the host's lines found nothing on, as a fans.json lost its marks, was thermi's only if Zero RPM is off, which
    // thermi alone leaves so; one with it on is left as it stands.
    private bool Back(IAdlxCard card)
    {
        if (_found.ContainsKey(card.Control))
        {
            return Restore(card);
        }

        if (card.Read() is not { Result: AdlxResult.Ok, Fans: { } now })
        {
            return false;
        }

        if (now.ZeroRpm)
        {
            return true;
        }

        if (!_notBack.Contains(card.Control))
        {
            Defaults(logger, card.Control);
        }

        return Restore(card);
    }

    private CardFans Found(IAdlxCard card) =>
        _found.TryGetValue(card.Control, out var found) && card.IsValid(found) ? found : card.Defaults;
}
