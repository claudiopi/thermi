using Thermi.Core.Pipe;

namespace Thermi.Core.Sensors.Gpus;

/// <summary>
/// Whether a GPUs' process fell silent, which ends it as dead: no first line within <see cref="FirstLine"/> of its start,
/// or no line for <see cref="Quiet"/> after one. Each host counts it the same way, with no power event to wait on or race:
/// when a tick of its own comes more than <see cref="Late"/> after the last, it slept, or was paused or frozen, and every
/// count starts over.
/// </summary>
/// <param name="time">The host's clock.</param>
/// <param name="firstLine">The limit for a first line, shorter in tests.</param>
/// <param name="quiet">The limit for each line after it, shorter in tests.</param>
public sealed class ChildSilence(TimeProvider time, TimeSpan firstLine, TimeSpan quiet)
{
    /// <summary>The read limit: opening a GPU or a rescan takes seconds, never this.</summary>
    public static readonly TimeSpan FirstLine = SnapshotBroadcast.ReadLimit;

    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan Late = TimeSpan.FromSeconds(5);

    private long _since = time.GetTimestamp();
    private bool _heard;
    private long? _ticked;

    /// <summary>A child that started now, with the limits of a real host.</summary>
    public ChildSilence(TimeProvider time)
        : this(time, FirstLine, Quiet)
    {
    }

    /// <summary>
    /// The host's tick, each second while the child runs: whether it has been silent past its limit. A tick that came more
    /// than <see cref="Late"/> after the last starts the count over.
    /// </summary>
    public bool Tick()
    {
        var now = time.GetTimestamp();
        if (_ticked is { } last && time.GetElapsedTime(last, now) > Late)
        {
            _since = now;
        }

        _ticked = now;
        return time.GetElapsedTime(_since, now) > (_heard ? quiet : firstLine);
    }

    public void Line()
    {
        _heard = true;
        _since = time.GetTimestamp();
    }
}
