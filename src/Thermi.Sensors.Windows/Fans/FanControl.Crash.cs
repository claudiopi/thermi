using Thermi.Core.Fans;
using Thermi.Sensors.Windows.Fans.Board;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// The way back after a crash. A header a crashed run held has lost the board's mode with that run's library, so it runs at
/// 100 % until Windows restarts, its marks kept and the library never closed, as its close would restore the crashed
/// run's duty; a Gigabyte board's headers and second controller have theirs written back into the new library first. Each
/// write that does not land, its bus held by another program, is tried again each second.
/// </summary>
internal sealed partial class FanControl
{
    /// <summary>How many seconds a Gigabyte controller is read back before its headers run at 100 % and the page offers to try again.</summary>
    public const int ReadBackTries = 5;

    /// <summary>How often "Give control back to the board" may try again.</summary>
    public static readonly TimeSpan GiveBackEvery = TimeSpan.FromSeconds(5);

    // Each Gigabyte chip whose way back has not landed: the read-backs it has left, 0 where only the person's give-back tries again.
    private readonly Dictionary<string, int> _boards = new(StringComparer.Ordinal);

    // Headers a crashed run held that wait for their 100 %, and the Gigabyte ones whose mark an earlier boot left.
    private readonly HashSet<string> _unwritten = new(StringComparer.Ordinal);
    private readonly HashSet<string> _earlier = new(StringComparer.Ordinal);

    // Headers this run wrote, which the library then holds in its own mode, writing them again only on a change.
    private readonly HashSet<string> _written = new(StringComparer.Ordinal);

    // Why a cooler a crashed run held went back.
    private const string CrashedRun = "the run that held it ended";

    private bool _broken;
    private long? _gaveBackAt;

    /// <summary>Whether a Gigabyte board's way back after a crash did not land, so the page offers "Give control back to the board".</summary>
    public bool BoardNotBack
    {
        get
        {
            lock (_gate)
            {
                return _boards.Count > 0;
            }
        }
    }

    /// <summary>"Give control back to the board": every Gigabyte chip whose tries ran out tries again, at most once each 5 s.</summary>
    public void GiveBoardBack()
    {
        lock (_gate)
        {
            var now = parts.Time.GetTimestamp();
            if (_gaveBackAt is { } asked && parts.Time.GetElapsedTime(asked, now) < GiveBackEvery)
            {
                return;
            }

            _gaveBackAt = now;
            foreach (var chip in _boards.Where(each => each.Value == 0).Select(each => each.Key).ToList())
            {
                _boards[chip] = ReadBackTries;
                BoardBack(chip);
            }
        }
    }

    // Every marked fan counts as crashed before anything is written, whether or not its write lands, or the board is found.
    // A GPU's cooler is not the board's: its card's own mode is its way back, which a give-back child of the GPUs' sets at
    // once, its mark cleared once it did; a file that cannot be read says nothing of which were held, so every one goes back.
    private void Marked(bool broken)
    {
        _broken = broken;
        var marked = _file.Fans.Where(fan => fan.Held is not null).Select(fan => fan.Control).ToList();
        _crashed.UnionWith(marked.Where(control => !IsGpu(control)));
        var coolers = marked.Where(IsGpu).ToList();
        if (broken)
        {
            parts.Coolers?.GiveEveryCoolerBack();
        }
        else if (coolers.Count > 0 && parts.Coolers is { } gpus)
        {
            coolers.ForEach(control => _unmarked[control] = CrashedRun);
            gpus.Tune(FoundCards(), []);
            gpus.GiveBack(coolers);
        }

        Counted();
    }

    private static bool IsGpu(string control) => control.StartsWith("/gpu-", StringComparison.Ordinal);

    // Before anything else is written: each Gigabyte chip marked gets its saved state back, then every other header marked
    // goes to 100 %. A file that cannot be read says nothing of which fans were held, or of what a Gigabyte board saved, so
    // every offered header goes to 100 %.
    private void Crashed()
    {
        var held = _broken
            ? [.. _board!.Headers.Where(header => _offers[header.Control].Offered)]
            : _board!.Headers.Where(header => _crashed.Contains(header.Control)).ToList();
        foreach (var chip in held.Where(header => !_broken && Gigabyte(header)).Select(header => header.Chip).Distinct(StringComparer.Ordinal))
        {
            _boards[chip] = ReadBackTries;
            BoardBack(chip);
        }

        Full([.. held.Where(header => _broken || !Gigabyte(header)).Select(header => header.Control)]);
    }

    // A mark of an earlier boot is cleared writing nothing, as the firmware set the header's mode as the PC started; but a
    // card ADLX tunes's is a crash's, as its driver may keep thermi's curve across a restart; and a Gigabyte header's keeps
    // the only saved state that turns the board's second controller back on, which a warm reboot may leave off, so it is
    // taken as a crash's, its controller read first.
    private void ClearEarlierBoot()
    {
        var earlier = _file.Fans.Where(fan => fan.Held is { } mark && mark.Boot != _boot).ToList();
        _earlier.UnionWith(earlier.Where(fan => fan.Held!.Saved is not null).Select(fan => fan.Control));
        var cleared = earlier.Where(fan => fan.Held is { Saved: null, Card: null }).Select(fan => fan.Control).ToList();
        if (cleared.Count == 0)
        {
            return;
        }

        _file = cleared.Aggregate(_file, (file, control) => file.GivenBack(control));
        Save();
        parts.Log.EarlierBoot(cleared.Count);
    }

    private void RetryBoards()
    {
        foreach (var (chip, left) in _boards.ToList())
        {
            if (left > 0)
            {
                BoardBack(chip);
            }
        }
    }

    // The chip's marked headers' saved state written back and restored by the library, then its controller read back; where
    // that cannot be written, or never reads back, every header of the chip runs at 100 %. A chip only an earlier boot marked
    // has its controller read first, which turns it on where it reads off, then read again: it is written only where that did not land.
    private void BoardBack(string chip)
    {
        var headers = _board!.Headers.Where(header => header.Chip == chip).ToList();
        var marked = headers.Where(header => _file.Find(header.Control)?.Held is not null).ToList();
        var saved = marked
            .Select(header => (header.Index, Fan: _file.Find(header.Control)!))
            .Select(each => new GigabyteSaved.Header(each.Index, each.Fan.Held!.Saved, FanCurves.Floor(each.Fan.Calibration)))
            .ToList();
        var earlier = marked.Count > 0 && marked.All(header => _earlier.Contains(header.Control));
        if (!TakeBus("given back to the board"))
        {
            return;
        }

        BoardWrite landed;
        try
        {
            landed = Back(headers.FirstOrDefault()?.Device, saved, earlier);
            foreach (var header in landed == BoardWrite.Landed ? headers.Where(header => _written.Contains(header.Control)) : [])
            {
                Default(header);
            }
        }
        finally
        {
            _bus!.Release();
        }

        Landed(chip, headers, landed);
    }

    private static BoardWrite Back(object? device, List<GigabyteSaved.Header> saved, bool earlier)
    {
        try
        {
            return saved.Count == 0 || saved[0].Kept is not { } first || !GigabyteSaved.Checked(device, saved) ? BoardWrite.NotWritten
                : earlier && Enumerable.Range(0, 2).Any(_ => GigabyteSaved.ReadBack(device, first)) ? BoardWrite.Landed
                : !GigabyteSaved.Write(device, saved) ? BoardWrite.NotWritten
                : GigabyteSaved.ReadBack(device, first) ? BoardWrite.Landed
                : BoardWrite.NotReadBack;
        }
        catch (System.Reflection.TargetInvocationException)
        {
            return BoardWrite.NotReadBack;
        }
    }

    private void Landed(string chip, List<FanHeader> headers, BoardWrite landed)
    {
        if (landed == BoardWrite.Landed)
        {
            _boards.Remove(chip);
            foreach (var header in headers)
            {
                _crashed.Remove(header.Control);
                _unwritten.Remove(header.Control);
                _earlier.Remove(header.Control);
                _held.Remove(header.Control);
                _file = _file.GivenBack(header.Control);
            }

            Save();
            Counted();
            parts.Log.BoardBack(chip);
            return;
        }

        // Fields that cannot be written now never can in this process; a controller that has not read back yet may next second.
        _boards[chip] = landed == BoardWrite.NotWritten ? 0 : Math.Max(0, _boards.GetValueOrDefault(chip) - 1);
        if (_boards[chip] == 0)
        {
            parts.Log.BoardNotBack(chip);
            Full([.. headers.Select(header => header.Control)]);
        }
    }

    // The headers that have no way back but 100 %, until Windows restarts or a Gigabyte board's give-back lands.
    private void Full(IReadOnlyList<string> controls)
    {
        foreach (var control in controls)
        {
            _crashed.Add(control);
            if (_unwritten.Add(control))
            {
                parts.Log.HeldByACrash(control);
            }
        }

        Counted();
        WriteFull();
    }

    private void WriteFull()
    {
        var headers = _board?.Headers.Where(header => _unwritten.Contains(header.Control)).ToList() ?? [];
        if (headers.Count == 0 || !TakeBus("set to 100 %"))
        {
            return;
        }

        try
        {
            foreach (var header in headers)
            {
                Write(header, 100);
            }
        }
        finally
        {
            _bus!.Release();
        }

        _board!.LeaveOpen();
    }

    private bool Gigabyte(FanHeader header) => FanChips.Default.Offer(new FanChip(Core.Bridge.HostOs.Windows, header.HardwareType, header.Chip)
    {
        Board = _board!.Maker,
        Library = parts.Library,
    }).Together;

    private enum BoardWrite
    {
        Landed,
        NotReadBack,
        NotWritten,
    }
}
