using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>
/// The GPUs' child's side of the cards ADLX tunes (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), under
/// <see cref="GpuCoolers"/>' lock. Each duty goes out as the card's curve, never under the safety ramp, Zero RPM off,
/// written only as it changes and read back after. Every way out writes back the curve and Zero RPM state the host's lines
/// say were found, or the card's defaults where those are not valid, and never resets the card to factory, which only the
/// first write after the person's yes may. A curve read back unlike the last written, or a write that asks for a reset, is
/// another program's: the card is let go, writing nothing, and said taken until the host stops sending its duty.
/// </summary>
internal sealed class AdlxCoolers(IAdlxFans adlx)
{
    /// <summary>AMD's cards' hardware type, which the allow list judges and whose limit the ramp takes.</summary>
    public const string Kind = "GpuAmd";

    // Held cards, with the curve last written to each: none yet for one adopted, or whose first write did not land.
    private readonly Dictionary<string, CardFans?> _held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CardFans> _found = new(StringComparer.Ordinal);
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    public bool Any => _held.Count > 0;

    public IEnumerable<string> Holding => _held.Keys;

    public IReadOnlyList<string> Taken => [.. _taken];

    /// <summary>Whether ADLX tunes the card of this control, which LibreHardwareMonitor's control then never touches.</summary>
    public bool Tunes(string control) => adlx.Cards().Any(card => card.Control == control);

    /// <summary>Each card as the host is told of it, with what it found only while not held, so a mark keeps what was there before thermi.</summary>
    public IEnumerable<CoolerOffer> Offers() =>
        adlx.Cards().Select(card => new CoolerOffer(card.Control, card.Name, Kind, card.Ranges.MinSpeed)
        {
            Asks = true,
            AutoTuning = card.AutoTuning,
            Found = _held.ContainsKey(card.Control) ? null : card.Read() is { Result: AdlxResult.Ok, Fans: { } fans } ? fans : card.Defaults,
        });

    /// <summary>A live child's line: cards to adopt held as they are, each duty set, and each held card it leaves out given back.</summary>
    public void Heard(CoolerLine line)
    {
        Remember(line.Found);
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
                Set(card, duty, line.Reset?.Contains(card.Control) == true);
            }
            else if (_held.Remove(card.Control))
            {
                Restore(card);
            }
        }
    }

    /// <summary>Every held card back, as the child ends.</summary>
    public void GiveBack()
    {
        foreach (var card in adlx.Cards().Where(card => _held.Remove(card.Control)))
        {
            Restore(card);
        }
    }

    /// <summary>A replaced child's: every held card left as it is, for its successor.</summary>
    public void Keep() => _held.Clear();

    /// <summary>
    /// A give-back child's: each card the host names back, or every one where no file told which were held; whether each
    /// read back what was written.
    /// </summary>
    public bool GiveNamedBack(CoolerLine line)
    {
        Remember(line.Found);
        _held.Clear();
        var back = true;
        foreach (var card in adlx.Cards().Where(card => line.All || line.Adopt.Contains(card.Control)))
        {
            back &= Restore(card);
        }

        return back;
    }

    private void Remember(IReadOnlyDictionary<string, CardFans>? found)
    {
        foreach (var (control, fans) in found ?? new Dictionary<string, CardFans>())
        {
            _found[control] = fans;
        }
    }

    // A first write after the person's yes resets the card to factory once, where its automatic tuning refuses any other.
    private void Set(IAdlxCard card, double duty, bool reset)
    {
        var first = !_held.TryGetValue(card.Control, out var last);
        if (first && reset && card.AutoTuning && card.ResetToFactory() != AdlxResult.Ok)
        {
            return;
        }

        if (last is not null && card.Read() is { Result: AdlxResult.Ok, Fans: var now } && !last.Same(now))
        {
            LetGo(card);
            return;
        }

        var curve = FanCurves.CardCurve(duty, Found(card), card.Ranges.MinSpeed, card.Ranges.MaxSpeed, PartLimits.Card(Kind));
        if (curve.Same(last))
        {
            return;
        }

        var written = card.Write(curve);
        if (written == AdlxResult.ResetNeeded)
        {
            LetGo(card);
            return;
        }

        _held[card.Control] = written == AdlxResult.Ok ? curve : last;
        if (written == AdlxResult.Ok && card.Read() is { Result: AdlxResult.Ok, Fans: var back } && !curve.Same(back))
        {
            LetGo(card);
        }
    }

    private void LetGo(IAdlxCard card)
    {
        _held.Remove(card.Control);
        _taken.Add(card.Control);
    }

    // A card whose automatic tuning came back on runs AMD Software's tuning again, which is back enough.
    private bool Restore(IAdlxCard card)
    {
        var fans = Found(card);
        return card.Write(fans) switch
        {
            AdlxResult.Ok => card.Read() is { Result: AdlxResult.Ok, Fans: var back } && fans.Same(back),
            AdlxResult.ResetNeeded => true,
            AdlxResult.Orphan or AdlxResult.Failed => false,
            _ => false,
        };
    }

    private CardFans Found(IAdlxCard card) =>
        _found.TryGetValue(card.Control, out var found) && card.IsValid(found) ? found : card.Defaults;
}
