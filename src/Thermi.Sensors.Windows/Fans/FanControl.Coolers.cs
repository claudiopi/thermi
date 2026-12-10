using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// The GPUs' coolers (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): the rules run them as a
/// board's fans, with no calibration and the driver's minimum as their floor, and each is marked in <c>fans.json</c> before
/// its first duty; but the GPUs' child sets them, which is sent every held cooler's duty each second, and once more after
/// one went back. Its way back is its card's own mode, which the child sets for a cooler a line leaves out, and for every
/// one once the host is silent for 5 s.
/// </summary>
internal sealed partial class FanControl
{
    // Held coolers, by control, with the duty each was last sent.
    private readonly Dictionary<string, double> _coolers = new(StringComparer.Ordinal);
    private IReadOnlyList<CoolerOffer> _coolerOffers = [];

    // Whether a cooler went back since the child was last told, which it learns from the next line.
    private bool _coolerBack;

    // Each step runs the coolers the child offered as it began, and the door takes a choice for one it offers now.
    private IEnumerable<FanSetup> CoolerSetups(bool on, bool full)
    {
        _coolerOffers = OfferedCoolers();
        return _coolerOffers.Select(cooler =>
            FanSetup.Of(_file.Find(cooler.Control) ?? new FanEntry(cooler.Control), on, null, null, full, cooler.Minimum));
    }

    private List<CoolerOffer> OfferedCoolers() => [.. (parts.Coolers?.Coolers ?? []).Where(cooler => CoolerOffer(cooler).Offered)];

    private FanOffer CoolerOffer(CoolerOffer cooler) =>
        FanChips.Default.Offer(new FanChip(HostOs.Windows, cooler.Kind, cooler.Name) { Library = parts.Library });

    private bool IsCooler(string control) => _coolers.ContainsKey(control) || _coolerOffers.Any(cooler => cooler.Control == control);

    private void ApplyCooler(FanDecision decision)
    {
        Judged(decision);
        if (decision.Duty is not { } duty)
        {
            CoolerBack(decision.Control, Why(decision.State));
        }
        else if (_coolers.ContainsKey(decision.Control) || MarkHeld(decision))
        {
            _coolers[decision.Control] = duty;
        }
    }

    // The mark goes only once the child was told, so a crash before then still finds the cooler marked.
    private void CoolerBack(string control, string why)
    {
        if (!_coolers.Remove(control))
        {
            return;
        }

        _coolerBack = true;
        SendCoolers();
        _file = _file.GivenBack(control);
        Save();
        parts.Log.GaveCoolerBack(control, why);
    }

    private void GiveCoolersBack(string why)
    {
        foreach (var control in _coolers.Keys.ToList())
        {
            CoolerBack(control, why);
        }

        Counted();
    }

    // Each second while a cooler is held, whatever else the step does: the child's dead-man switch counts on the lines.
    private void SendCoolers()
    {
        if (parts.Coolers is not { } coolers || (_coolers.Count == 0 && !_coolerBack))
        {
            return;
        }

        coolers.Send(new Dictionary<string, double>(_coolers, StringComparer.Ordinal));
        _coolerBack = false;
    }

    private FanViewFan ViewedCooler(CoolerOffer cooler) =>
        FanViewFan.Of(
            cooler.Control, cooler.Name, _file.Find(cooler.Control), CoolerOffer(cooler), _shown, _states.GetValueOrDefault(cooler.Control, FanState.Auto));
}
