using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>
/// A card ADLX matched once, kept for as long as the process runs: while ADLX is down, before a start after a sign-out or
/// a failure, its binding is gone and every call answers an orphan's result, calling nothing, so the card stays ADLX's and
/// no other writer takes it; each start of ADLX binds it again.
/// </summary>
internal sealed class KeptCard(TunedCard first) : IAdlxCard
{
    private volatile TunedCard _now = first;

    public string Control => _now.Control;

    public string Name => _now.Name;

    public bool AutoTuning => _now.AutoTuning;

    public CardRanges Ranges => _now.Ranges;

    public CardFans Defaults => _now.Defaults;

    public void Bind(TunedCard card) => _now = card;

    public CardRead Read() => _now.Read();

    public bool IsValid(CardFans fans) => _now.IsValid(fans);

    public AdlxResult Write(CardFans fans) => _now.Write(fans);

    public AdlxResult ResetToFactory() => _now.ResetToFactory();
}
