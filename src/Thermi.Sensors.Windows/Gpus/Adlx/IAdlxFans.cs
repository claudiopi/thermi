using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

internal enum AdlxResult
{
    Ok,

    /// <summary><c>ADLX_RESET_NEEDED</c>: AMD Software's automatic tuning is on, and only a reset to factory lets a fan write through.</summary>
    ResetNeeded,

    /// <summary><c>ADLX_ORPHAN_OBJECTS</c>: nobody is signed in at the PC, and ADLX answers nothing until the next sign-in.</summary>
    Orphan,

    Failed,
}

internal sealed record CardRanges(double MinSpeed, double MaxSpeed);

/// <summary>What a read of a card's fan tuning gave: its tuning, where the result is <see cref="AdlxResult.Ok"/>.</summary>
internal sealed record CardRead(AdlxResult Result, CardFans? Fans);

/// <summary>
/// The cards whose fan AMD's ADLX library tunes (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), in the GPUs' child:
/// none before the host's first line woke it, nor where the driver's ADLX is missing or older than 1.4.
/// </summary>
internal interface IAdlxFans
{
    IReadOnlyList<IAdlxCard> Cards();

    /// <summary>What the child says of ADLX and its cards in its next line, for the host's log.</summary>
    AdlxNews News { get; }

    /// <summary>
    /// The host's line came, as fan control is on or a card goes back: ADLX starts, and is tried again from then on, so it
    /// never runs on a PC whose person never turned fan control on.
    /// </summary>
    void Wake();

    /// <summary>
    /// Whether ADLX tunes, or may yet tune, the card of this control, which LibreHardwareMonitor's control then never writes:
    /// a card it matched, and any AMD GPU it has not answered for, unless its library is missing or too old, which the first
    /// question settles, starting nothing.
    /// </summary>
    bool MayTune(string control);

    /// <summary>
    /// The control is Overdrive 5's for the life of the process, as a line handed it over held through it: ADLX never takes
    /// it, unless it already tunes its card here.
    /// </summary>
    void Free(string control);
}

/// <summary>A card ADLX says it tunes the fan of: <c>IsSupportedManualFanTuning</c> answered yes, and its fan tuning states read.</summary>
internal interface IAdlxCard
{
    /// <summary>Its control's id, as LibreHardwareMonitor names the card's, so the card's sensors read beside it.</summary>
    string Control { get; }

    string Name { get; }

    /// <summary>Whether AMD Software's one-click automatic tuning is on, which answers a fan write with <see cref="AdlxResult.ResetNeeded"/>.</summary>
    bool AutoTuning { get; }

    CardRanges Ranges { get; }

    /// <summary>The card's own default fan tuning states, from <c>IADLXManualFanTuning1</c>.</summary>
    CardFans Defaults { get; }

    CardRead Read();

    bool IsValid(CardFans fans);

    AdlxResult Write(CardFans fans);

    /// <summary>Every tuning of the card, GPU, VRAM, power and fan, back to its factory values, AMD Software's automatic tuning with them.</summary>
    AdlxResult ResetToFactory();
}

/// <summary>No card ADLX tunes, as where its library is not loaded.</summary>
internal sealed class NoAdlxFans : IAdlxFans
{
    public static NoAdlxFans Instance { get; } = new();

    public IReadOnlyList<IAdlxCard> Cards() => [];

    public AdlxNews News { get; } = new();

    public void Wake()
    {
        // Nothing to start.
    }

    public bool MayTune(string control) => false;

    public void Free(string control)
    {
        // ADLX takes no control.
    }
}
