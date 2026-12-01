namespace Thermi.Core.Sensors.Gpus;

/// <summary>
/// When the next GPUs' process may start (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md). A death rests the
/// GPUs <see cref="FirstRest"/>, doubling while children keep dying up to <see cref="MostRest"/>, and back to the first
/// once the GPUs read for <see cref="Quiet"/> with no death: a death is the strongest sign of a resetting driver. An ask
/// for a successor less than <see cref="Quiet"/> after the last one was answered is held back the same way, so a GPU that
/// fails in every child costs one opening each rest. Tests give a shorter first rest, and the rest scale with it.
/// </summary>
public sealed class ChildRests(TimeProvider time, TimeSpan firstRest)
{
    public static readonly TimeSpan FirstRest = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan MostRest = FirstRest * 10;

    public static readonly TimeSpan Quiet = FirstRest * 10;

    private int _deaths;
    private int _asks;
    private long? _readingSince;
    private long? _answered;
    private bool _asked;
    private long? _until;

    public ChildRests(TimeProvider time)
        : this(time, FirstRest)
    {
    }

    /// <summary>How long a rest still holds the next start back.</summary>
    public TimeSpan Left => _until is { } until && time.GetElapsedTime(time.GetTimestamp(), until) is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>The child read was heard from: the GPUs read.</summary>
    public void Read() => _readingSince ??= time.GetTimestamp();

    /// <summary>A child died, or a successor before its first line.</summary>
    public void Died()
    {
        var now = time.GetTimestamp();
        if (_readingSince is { } since && time.GetElapsedTime(since, now) >= firstRest * 10)
        {
            _deaths = 0;
        }

        _readingSince = null;
        Hold(now, Rest(_deaths++));
    }

    /// <summary>The child read asked for a successor, once.</summary>
    public void Asked()
    {
        var now = time.GetTimestamp();
        var soon = _answered is { } answered && time.GetElapsedTime(answered, now) < firstRest * 10;
        _asks = soon ? _asks : 0;
        _asked = true;
        Hold(now, soon ? Rest(_asks++) : TimeSpan.Zero);
    }

    /// <summary>A child started, which answers the ask, if one waited.</summary>
    public void Started()
    {
        if (_asked)
        {
            _answered = time.GetTimestamp();
            _asked = false;
        }
    }

    private TimeSpan Rest(int before) => before >= 4 ? firstRest * 10 : firstRest * (1 << before);

    private void Hold(long now, TimeSpan rest)
    {
        var until = now + (long)(rest.TotalSeconds * time.TimestampFrequency);
        _until = _until is { } held && held > until ? held : until;
    }
}
