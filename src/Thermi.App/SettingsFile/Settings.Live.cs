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

    // The overlay's: what the window shows before its write lands, when it last said so, and whether it said it landed.
    private ThermiConfig? _live;
    private long _liveAt = long.MinValue;
    private bool _landed;

    /// <summary>
    /// Raised in the window as each edit of its own shows, before its write, and on any thread once its edits up to a time
    /// landed in the file or failed to.
    /// </summary>
    public event EventHandler<LiveEventArgs>? Edited;

    /// <summary>Raised in the overlay once what the window said it shows changed what the overlay shows.</summary>
    public event EventHandler? LiveChanged;

    /// <summary>
    /// What the settings window says it shows, shown at once under the overlay's own drags and edits until a read of the
    /// file finds it; or that its edits landed or failed, which reads the file, shown alone from that read on, so the
    /// overlay never shows what it read before the write meanwhile. What the window said before what it last said is
    /// late, and unreadable settings are none of its, so both change nothing.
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
            if (live.Revision < _liveAt)
            {
                return;
            }

            _liveAt = live.Revision;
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
            (_liveAt, _landed) = (long.MinValue, false);
        }

        Layer(null);
    }

    // What the overlay's own drags and edits show over: what the window shows before its write lands, or the file.
    private ThermiConfig Under() => _live ?? _read;

    // A change of what the window shows, or none, raises LiveChanged only when what the overlay shows changed.
    private void Layer(ThermiConfig? live)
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
            Edited?.Invoke(this, new LiveEventArgs(new Live(edited, null)));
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
}
