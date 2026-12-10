using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>
/// What the GPUs' child says of ADLX in its next line, as the host logs it: each state ADLX enters, only as it changes, and
/// what each card did, at most <see cref="AdlxSaid.Most"/> a line, each within the bounds the host reads it in.
/// </summary>
internal sealed class AdlxNews
{
    private readonly Lock _lock = new();
    private List<AdlxSaid> _news = [];
    private AdlxSaid? _state;

    /// <summary>The state ADLX is in now, said once until it changes.</summary>
    public void State(AdlxSaying said, string? about = null, int number = 0) => Tell(Of(said, about, number), state: true);

    /// <summary>What a card did, said each time.</summary>
    public void Card(AdlxSaying said, string control, int number = 0) => Tell(Of(said, control, number), state: false);

    /// <summary>What was said since the last line, which it takes; null for nothing.</summary>
    public IReadOnlyList<AdlxSaid>? Take()
    {
        lock (_lock)
        {
            if (_news.Count == 0)
            {
                return null;
            }

            var news = _news;
            _news = [];
            return news;
        }
    }

    private static AdlxSaid Of(AdlxSaying said, string? about, int number) => new(said)
    {
        About = about is { Length: > AdlxSaid.LongestAbout } ? about[..AdlxSaid.LongestAbout] : about,
        Number = Math.Clamp(number, 0, AdlxSaid.Largest),
    };

    private void Tell(AdlxSaid said, bool state)
    {
        lock (_lock)
        {
            if (state && said == _state)
            {
                return;
            }

            _state = state ? said : _state;
            if (_news.Count < AdlxSaid.Most)
            {
                _news.Add(said);
            }
        }
    }
}
