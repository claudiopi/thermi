using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>What an ADLX call answered, by ADLX's own outcomes.</summary>
internal enum AdlxResult
{
    Ok,

    /// <summary><c>ADLX_RESET_NEEDED</c>: AMD Software's automatic tuning is on, and only a reset to factory lets a fan write through.</summary>
    ResetNeeded,

    /// <summary><c>ADLX_ORPHAN_OBJECTS</c>: nobody is signed in at the PC, and ADLX answers nothing until the next sign-in.</summary>
    Orphan,

    Failed,
}

/// <summary>A card's fan speeds and temperatures its curve may use, as ADLX gives them.</summary>
internal sealed record CardRanges(double MinSpeed, double MaxSpeed, double MinTemperature, double MaxTemperature);

/// <summary>What a read of a card's fan tuning gave: its tuning, where the result is <see cref="AdlxResult.Ok"/>.</summary>
internal sealed record CardRead(AdlxResult Result, CardFans? Fans);

/// <summary>
/// The cards whose fan AMD's ADLX library tunes (docs/adr/0047-amd-gpus-fans-are-set-through-adlx.md), in the GPUs' child:
/// none before ADLX started, or where the driver's ADLX is older than 1.4.
/// </summary>
internal interface IAdlxFans
{
    IReadOnlyList<IAdlxCard> Cards();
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

    /// <summary>The card's curve and Zero RPM state now.</summary>
    CardRead Read();

    /// <summary>Whether the card takes these states, as <c>IsValidFanTuningStates</c> says.</summary>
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
}
