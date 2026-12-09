using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// How the fans open the board: alone, with its bus held, as the library finds its chips only if it takes the bus within
/// 100 ms; and again where it misses a header a crashed run held.
/// </summary>
internal sealed partial class FanControl
{
    /// <summary>How long after its first opening the board is opened again while it misses a header a crashed run held, twice as long each time.</summary>
    public static readonly TimeSpan ReopenEvery = TimeSpan.FromMinutes(1);

    /// <summary>How many times the board is opened again before a missing header is said lost until Windows restarts.</summary>
    public const int MostReopens = 3;

    private long? _reopenedAt;
    private int _reopens;
    private bool _lost;

    // The board opens with its bus held, which the library needs to find its chips; one that misses a header a crashed run
    // held is said, and opened again. While another program holds the bus, each step tries again.
    private bool OpenBoard()
    {
        if (_board is not null)
        {
            return true;
        }

        _bus ??= parts.Bus();
        if (!TakeBus("found on the board"))
        {
            return false;
        }

        try
        {
            var board = parts.Board(false);
            if (Missing(board) is { Length: > 0 } missing)
            {
                parts.Log.MarkedMissing(missing);
                board = parts.Board(true);
                _reopenedAt = parts.Time.GetTimestamp();
            }

            _board = board;
            _offers = _board.Headers.ToDictionary(header => header.Control, Offer, StringComparer.Ordinal);
        }
        finally
        {
            _bus.Release();
        }

        Crashed();
        if (_on)
        {
            AskedToCalibrate();
        }

        return true;
    }

    private string Missing(IFanBoard board) =>
        string.Join(", ", _crashed.Where(control => board.Headers.All(header => header.Control != control)));

    // A Gigabyte board is offered only where the pinned library's saved state can be written back after a crash.
    private FanOffer Offer(FanHeader header)
    {
        var offer = FanChips.Default.Offer(new FanChip(HostOs.Windows, header.HardwareType, header.Chip) { Board = _board!.Maker, Library = parts.Library });
        return offer.Together && !GigabyteSaved.Fits(header.Device) ? new FanOffer(FanRefusal.LibraryVersion) : offer;
    }

    // A marked header the board still lacks after its reopening: the board is opened again 1, 2 and 4 minutes later, then the
    // header is said lost, for the page to ask for a restart. Each opening's library forgets every header this run wrote,
    // restoring each, a Gigabyte controller too, so each crashed one goes to 100 % again and each held one is set again.
    private void Reopen()
    {
        if (_reopenedAt is not { } reopened || _lost || Missing(_board!).Length == 0
            || parts.Time.GetElapsedTime(reopened) < ReopenEvery * (1 << _reopens))
        {
            return;
        }

        if (_reopens == MostReopens)
        {
            _lost = true;
            parts.Log.MarkedLost(Missing(_board!));
            return;
        }

        if (!TakeBus("found on the board"))
        {
            return;
        }

        try
        {
            (_reopenedAt, _reopens) = (parts.Time.GetTimestamp(), _reopens + 1);
            _board = parts.Board(true);
            _offers = _board.Headers.ToDictionary(header => header.Control, Offer, StringComparer.Ordinal);
            _written.Clear();
        }
        finally
        {
            _bus!.Release();
        }

        Crashed();
        SetAgain();
    }
}
