extern alias sensors;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Gpus;
using sensors::Thermi.Sensors.Windows.Gpus.Adlx;

namespace Thermi.Windows.Tests.Sensors.Gpus;

public sealed class AdlxBindingTests
{
    // ADLX 1.4 as a full version, the first with the card's default fan states.
    private const ulong Adlx14 = (1UL << 48) | (4UL << 32);

    private static readonly IReadOnlyList<AmdControl> Lhm =
        [new(@"PCI\VEN_1002&DEV_744C&SUBSYS_0E3B1002&REV_C8", "/gpu-amd/1/control/0", "GPU Fan")];

    // The binding over a fake of ADLX's tables, as its C headers lay them out: a driver older than ADLX 1.4 offers no card;
    // a newer one offers the GPU LibreHardwareMonitor names, by its PnP id, and not the other; its ranges, defaults, curve,
    // automatic tuning and checks read, its writes land, and ADLX's results map to the seam's, an orphan's letting go of
    // every object it held until ADLX starts again. Every slot it calls is the one the headers name, and it releases all it took.
    [Fact]
    public void TheBindingCallsTheSlotsAdlxsHeadersLayOut()
    {
        var time = new FakeTimeProvider();
        using var adlx = new FakeAdlx("1.3");
        using (var old = new AdlxFans(() => adlx.Exports, () => Lhm, time, NullLogger.Instance))
        {
            Assert.Empty(old.Cards());
        }

        adlx.Version = "1.4";
        var fans = new AdlxFans(() => adlx.Exports, () => Lhm, time, NullLogger.Instance);
        var card = Assert.Single(fans.Cards());
        Assert.Equal((Adlx14, "/gpu-amd/1/control/0", "GPU Fan", new CardRanges(20, 100)), (adlx.Asked, card.Control, card.Name, card.Ranges));
        Assert.True(card.Defaults.Same(FakeAdlx.Defaults));
        Assert.True(card.Read() is { Result: AdlxResult.Ok, Fans: { } found } && found.Same(FakeAdlx.Person));
        Assert.False(card.AutoTuning);
        adlx.AutoTuned = true;
        Assert.True(card.AutoTuning);

        var curve = FakeAdlx.Fans(zeroRpm: false, (30, 40), (50, 50), (65, 60), (80, 80), (95, 100));
        Assert.True(card.IsValid(curve));
        Assert.False(card.IsValid(FakeAdlx.Fans(zeroRpm: false, (30, 10), (50, 50), (65, 60), (80, 80), (95, 100))));
        Assert.Equal(AdlxResult.Ok, card.Write(curve));
        Assert.True(card.Read().Fans?.Same(curve));
        Assert.Equal(AdlxResult.Ok, card.ResetToFactory());
        adlx.Answer = 18;
        var reset = card.Write(curve);
        adlx.Answer = 3;
        var failed = card.Write(curve);
        adlx.Answer = 11;
        var orphan = card.Write(curve);
        Assert.Equal((AdlxResult.ResetNeeded, AdlxResult.Failed, AdlxResult.Orphan, 1), (reset, failed, orphan, adlx.Resets));

        Assert.Equal(AdlxResult.Orphan, card.Read().Result);
        Assert.Empty(fans.Cards());
        time.Advance(AdlxFans.Again);
        Assert.Single(fans.Cards());
        fans.Dispose();
        Assert.Equal((2, 2, 0, 0), (adlx.Started, adlx.Terminated, adlx.Wrong, adlx.Held));
    }
}
