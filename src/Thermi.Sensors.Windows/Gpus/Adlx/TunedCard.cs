using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;
using static Thermi.Sensors.Windows.Gpus.Adlx.AdlxCalls;

namespace Thermi.Sensors.Windows.Gpus.Adlx;

/// <summary>
/// A card ADLX tunes the fan of, through its GPU and its <c>IADLXManualFanTuning1</c>, which it holds until ADLX stops or
/// orphans them, under its <see cref="AdlxFans"/>' lock. Once they are gone, every call answers an orphan's result, calling
/// nothing, as their memory is no longer ADLX's.
/// </summary>
internal sealed class TunedCard(AdlxFans owner, nint services, nint gpu, nint fan, AmdControl named) : IAdlxCard
{
    private bool _zeroRpm;

    public string Control => named.Control;

    public string Name => named.Name;

    public bool AutoTuning => owner.Locked(() => !Gone && AutoTuned());

    public CardRanges Ranges { get; private set; } = new(0, 100);

    public CardFans Defaults { get; private set; } = new([], ZeroRpm: false);

    public bool Gone { get; private set; }

    /// <summary>Reads what never changes: its ranges, whether it has Zero RPM, and its defaults; then whether its states read.</summary>
    public bool Opened()
    {
        if (AdlxCalls.Ranges(fan, out var ranges) != AdlxResult.Ok || Flag(fan, IsSupportedZeroRpm, out _zeroRpm) != AdlxResult.Ok)
        {
            return false;
        }

        var zero = false;
        var defaults = States(fan, GetDefaultFanTuningStates, out var curve);
        if (defaults != AdlxResult.Ok || (_zeroRpm && Flag(fan, GetDefaultZeroRpmState, out zero) != AdlxResult.Ok))
        {
            return false;
        }

        (Ranges, Defaults) = (ranges, new CardFans(curve, zero));
        return Fans().Result == AdlxResult.Ok;
    }

    public CardRead Read() => owner.Locked(() => Gone ? new CardRead(AdlxResult.Orphan, null) : Told(Fans()));

    public bool IsValid(CardFans fans) => owner.Locked(() =>
    {
        if (Gone)
        {
            return false;
        }

        var invalid = 0;
        var result = Filled(fans, out var states);
        result = result == AdlxResult.Ok ? AdlxCalls.IsValid(fan, states, out invalid) : result;
        Drop(states, result);
        return Told(result) == AdlxResult.Ok && invalid < 0;
    });

    public AdlxResult Write(CardFans fans) => owner.Locked(() =>
    {
        if (Gone)
        {
            return AdlxResult.Orphan;
        }

        var written = Filled(fans, out var states);
        written = written == AdlxResult.Ok ? With(fan, SetFanTuningStates, states) : written;
        Drop(states, written);
        written = written == AdlxResult.Ok && _zeroRpm ? SetFlag(fan, SetZeroRpmState, fans.ZeroRpm) : written;
        return Told(written);
    });

    public AdlxResult ResetToFactory() => owner.Locked(() => Gone ? AdlxResult.Orphan : Told(With(services, AdlxCalls.ResetToFactory, gpu)));

    /// <summary>Lets go of the GPU and its fan tuning, released while ADLX holds them, and forgotten once it orphaned them.</summary>
    public void Leave(bool release)
    {
        if (release && !Gone)
        {
            AdlxCalls.Drop(fan);
            AdlxCalls.Drop(gpu);
        }

        Gone = true;
    }

    // The orphan result of any call tells the owner, which lets every object go.
    private AdlxResult Told(AdlxResult result)
    {
        if (result == AdlxResult.Orphan)
        {
            owner.Orphaned();
        }

        return result;
    }

    private CardRead Told(CardRead read) => new(Told(read.Result), read.Fans);

    private CardRead Fans()
    {
        var read = States(fan, GetFanTuningStates, out var curve);
        var zero = false;
        read = read == AdlxResult.Ok && _zeroRpm ? Flag(fan, GetZeroRpmState, out zero) : read;
        return read == AdlxResult.Ok ? new CardRead(read, new CardFans(curve, zero)) : new CardRead(read, null);
    }

    // AMD Software's one-click automatic tuning: an undervolted GPU, or an overclocked GPU or VRAM.
    private bool AutoTuned()
    {
        if (Flag(services, IsSupportedAutoTuning, gpu, out var supported) != AdlxResult.Ok || !supported
            || Get(services, GetAutoTuning, gpu, out var tuning) != AdlxResult.Ok)
        {
            return false;
        }

        var found = Query(tuning, "IADLXGPUAutoTuning", out var auto);
        Drop(tuning, found);
        if (found != AdlxResult.Ok)
        {
            return false;
        }

        var (on, result) = (false, AdlxResult.Ok);
        for (var slot = IsCurrentUndervoltGpu; slot <= IsCurrentOverclockVram && !on && result != AdlxResult.Orphan; slot++)
        {
            result = Flag(auto, slot, out var current);
            on = result == AdlxResult.Ok && current;
        }

        Drop(auto, result);
        _ = Told(result);
        return on;
    }

    // What ADLX orphaned is no longer its memory, so it is never released.
    private static void Drop(nint item, AdlxResult result)
    {
        if (result != AdlxResult.Orphan)
        {
            AdlxCalls.Drop(item);
        }
    }

    // A list of states the card hands out, as a curve of whole degrees and percents.
    private static AdlxResult States(nint fan, int slot, out List<CurvePoint> curve)
    {
        curve = [];
        var result = Get(fan, slot, out var states);
        for (var index = 0; result == AdlxResult.Ok && index < Count(states); index++)
        {
            result = At(states, index, out var state);
            var temperature = 0;
            var speed = 0;
            result = result == AdlxResult.Ok ? Number(state, GetTemperature, out temperature) : result;
            result = result == AdlxResult.Ok ? Number(state, GetFanSpeed, out speed) : result;
            Drop(state, result);
            curve.Add(new CurvePoint(temperature, speed));
        }

        Drop(states, result);
        return result;
    }

    // The card's empty states, filled with a curve of as many points, in whole degrees and percents; the caller releases them.
    private AdlxResult Filled(CardFans fans, out nint states)
    {
        var result = Get(fan, GetEmptyFanTuningStates, out states);
        if (result == AdlxResult.Ok && Count(states) != fans.Curve.Count)
        {
            return AdlxResult.Failed;
        }

        for (var index = 0; result == AdlxResult.Ok && index < fans.Curve.Count; index++)
        {
            result = At(states, index, out var state);
            result = result == AdlxResult.Ok ? SetNumber(state, SetTemperature, (int)Math.Round(fans.Curve[index].Temperature)) : result;
            result = result == AdlxResult.Ok ? SetNumber(state, SetFanSpeed, (int)Math.Round(fans.Curve[index].Duty)) : result;
            Drop(state, result);
        }

        return result;
    }
}
