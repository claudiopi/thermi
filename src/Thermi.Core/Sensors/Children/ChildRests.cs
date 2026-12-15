namespace Thermi.Core.Sensors.Children;

/// <summary>
/// When a host's next child may start (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md,
/// docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md). A death rests the next <see cref="FirstRest"/>, doubling while
/// children keep dying, up to ten first rests after a fault, which the next child would repeat, and up to
/// <c>silenceRests</c> after a silence, as a game that starves every CPU's child; deaths of both kinds share one count, and
/// the last one's kind sets the cap. A successor stuck as it took over is the one death that may rest nothing. Back to the
/// first once the child read for ten first rests with no death. An ask for a successor less than ten first rests after the
/// last one was answered is held back the same way, so a GPU that fails in every child costs one opening each rest. Tests
/// give a shorter first rest, and the rest scale with it.
/// </summary>
public sealed class ChildRests(TimeProvider time, TimeSpan firstRest, int silenceRests)
{
    public static readonly TimeSpan FirstRest = TimeSpan.FromMinutes(1);

    private const int FaultRests = 10;

    private int _deaths;
    private int _asks;
    private long? _readingSince;
    private long? _answered;
    private bool _asked;
    private long? _until;

    public TimeSpan Left => _until is { } until && time.GetElapsedTime(time.GetTimestamp(), until) is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    public void Read() => _readingSince ??= time.GetTimestamp();

    /// <summary>
    /// A child died. One <paramref name="tookOver"/>, a successor ended silent soon after it replaced a child that read,
    /// rests nothing when it is the first death since a calm stretch: it was stuck as it opened, and the next opens anew.
    /// </summary>
    public void Died(bool fault, bool tookOver = false)
    {
        var now = time.GetTimestamp();
        // Reading counts only past the last rest: an old child read on through it, as successors kept dying, is no quiet.
        if (_readingSince is { } since && time.GetElapsedTime(Math.Max(since, _until ?? since), now) >= firstRest * 10)
        {
            _deaths = 0;
        }

        _readingSince = null;
        var rest = tookOver && !fault && _deaths == 0 ? TimeSpan.Zero : Rest(_deaths, fault ? FaultRests : silenceRests);
        _deaths++;
        Hold(now, rest);
    }

    public void Asked()
    {
        var now = time.GetTimestamp();
        var soon = _answered is { } answered && time.GetElapsedTime(answered, now) < firstRest * 10;
        _asks = soon ? _asks : 0;
        _asked = true;
        Hold(now, soon ? Rest(_asks++, FaultRests) : TimeSpan.Zero);
    }

    public void Started()
    {
        if (_asked)
        {
            _answered = time.GetTimestamp();
            _asked = false;
        }
    }

    private TimeSpan Rest(int before, int cap) => firstRest * Math.Min(1 << Math.Min(before, 4), cap);

    private void Hold(long now, TimeSpan rest)
    {
        var until = now + (long)(rest.TotalSeconds * time.TimestampFrequency);
        _until = _until is { } held && held > until ? held : until;
    }
}
