using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Children;

/// <summary>A child as its <see cref="ChildHost"/> keeps it: its process, its silence, and what the host said of it.</summary>
internal sealed class HostedChild(IChild process, ChildSilence silence, long started)
{
    public IChild Process { get; } = process;

    public ChildSilence Silence { get; } = silence;

    public long Started { get; } = started;

    public TaskCompletionSource First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Heard { get; set; }

    public bool Asked { get; set; }

    /// <summary>
    /// Whether its first line replaced a child that read and asked for no successor, as at a rescan: one asked for may be
    /// opening a driver still resetting, which a death's rest waits out.
    /// </summary>
    public bool TookOver { get; set; }

    /// <summary>The coolers its last line said it holds, which its death leaves in their manual mode.</summary>
    public IReadOnlyList<string> Holding { get; set; } = [];

    /// <summary>
    /// The lines it was sent that no line of its says it read yet, by number, with the coolers each gave it a duty for or
    /// to adopt, which it may hold before a line of its says so.
    /// </summary>
    public List<(long Seq, IReadOnlyList<string> Controls)> Unheard { get; } = [];

    /// <summary>What its death may leave in their manual mode.</summary>
    public IEnumerable<string> Manual => Holding.Union(Unheard.SelectMany(line => line.Controls), StringComparer.Ordinal);

    /// <summary>Why the host ended it, once it did, and when.</summary>
    public string? How { get; set; }

    public long Ended { get; set; }

    public bool SaidThere { get; set; }

    public bool SaidDropped { get; set; }

    public bool SaidRefused { get; set; }

    public long SaidSince { get; set; } = started;

    public int Said { get; set; }
}
