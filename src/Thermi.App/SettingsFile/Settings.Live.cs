using Thermi.Core.Messages;
using Thermi.Core.Settings;

namespace Thermi.App.SettingsFile;

/// <summary>
/// The settings window's edits on the overlay before they land (docs/adr/0038-the-windows-edits-show-before-they-land.md):
/// the window tells each as it shows, and once the file has it or failed to take it; the overlay shows what it was told
/// under its own drags and edits until a read of the file has it, or reads the file once the window says it landed or
/// failed, or the window closes.
/// </summary>
internal sealed partial class Settings
{
    // The window's: when its last edit was made, and up to when its edits are written or failed to be.
    private long _edited;
    private long _settled;

    // The overlay's: what the window shows before its write lands, when it last said so, and up to when it said its edits
    // landed, with whether what it showed still waits on a read of the file for that.
    private ThermiConfig? _live;
    private long _liveAt = long.MinValue;
    private long _landedAt = long.MinValue;
    private bool _landed;

    /// <summary>
    /// Raised as each edit of this process's shows, before its write, and on any thread once its edits up to a time landed
    /// in the file or failed to: what the settings window tells the overlay.
    /// </summary>
    public event EventHandler<LiveEventArgs>? Shown;

    /// <summary>Raised in the overlay once what the window said it shows changed what the overlay shows.</summary>
    public event EventHandler? LiveChanged;

    /// <summary>
    /// What the settings window says it shows, shown at once under the overlay's own drags and edits until a read of the
    /// file finds it; or that its edits landed or failed, which reads the file, shown alone from that read on, so the
    /// overlay never shows what it read before the write meanwhile. What the window said before what it last said, or
    /// not after it said its edits landed, is late; a time yet to come, which the clock both share has not reached, and
    /// unreadable settings are none of the window's: none changes anything.
    /// </summary>
    public void ShowLive(Live live)
    {
        ThermiConfig? config = null;
        if (live.Settings is { } text)
        {
            var (read, problem) = ThermiConfigJson.Read(text);
            if (problem is not null)
            {
                return;
            }

            config = read;
        }

        lock (_lock)
        {
            if (live.Revision < _liveAt || live.Revision > _time.GetTimestamp() || (config is not null && live.Revision <= _landedAt))
            {
                return;
            }

            _liveAt = live.Revision;
            _landedAt = config is null ? live.Revision : _landedAt;
            _landed = config is null;
        }

        if (config is not null)
        {
            Layer(config);
        }
        else
        {
            FileChanged();
        }
    }

    /// <summary>The window closed: the file alone is what shows, and the next window's times count afresh.</summary>
    public void EndLive()
    {
        lock (_lock)
        {
            (_liveAt, _landedAt, _landed) = (long.MinValue, long.MinValue, false);
            if (_live is null || _state is not { } before)
            {
                _live = null;
                return;
            }

            _live = null;
            _state = before with { Config = _pending.Over(Under()) };
        }

        // As a read of the file does: what shows is the file's.
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // What the overlay's own drags and edits show over: what the window shows before its write lands, or the file.
    private ThermiConfig Under() => _live ?? _read;

    // What the window shows, raising LiveChanged only when it changed what the overlay shows.
    private void Layer(ThermiConfig live)
    {
        bool changed;
        lock (_lock)
        {
            _live = live;
            if (_state is not { } before)
            {
                return;
            }

            _state = before with { Config = _pending.Over(Under()) };
            changed = ThermiConfigJson.Write(before.Config) != ThermiConfigJson.Write(_state.Config);
        }

        if (changed)
        {
            LiveChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // Each edit made before the write began is in the file now, or failed to land, as a read-only file's.
    private void Settled(long edited)
    {
        if (edited > _settled)
        {
            _settled = edited;
            Shown?.Invoke(this, new LiveEventArgs(new Live(edited, null)));
        }
    }

    // Whether the window said its write landed while what it showed still shows: the next read shows the file however it reads.
    private bool Landing()
    {
        lock (_lock)
        {
            return _landed && _live is not null;
        }
    }

    // A read of the file that holds what the window showed, or any once it said its write landed or failed: the file alone
    // shows from then.
    private void CaughtUp(ThermiConfig? read)
    {
        if (read is not null && _live is not null && (_landed || ThermiConfigJson.Write(read) == ThermiConfigJson.Write(_live)))
        {
            (_live, _landed) = (null, false);
        }
    }

    // A write of the overlay's own landed, which what the window showed lacks: the file shows from then, with the drags and
    // edits just written, and the window's edit again with its next word or its write. Under the lock.
    private void Wrote() => (_live, _landed) = (null, false);
}
