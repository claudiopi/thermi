extern alias sensors;

using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Gpus.Adlx;
using Thermi.Core.Sensors.Children;

namespace Thermi.Windows.Tests.Sensors.Gpus;

public sealed class AdlxBindingTests
{
    // ADLX 1.4 as a full version, the first with the card's default fan states.
    private const ulong Adlx14 = (1UL << 48) | (4UL << 32);

    private const string Card = "/gpu-amd/1/control/0";
    private const string Twins = "/gpu-amd/2/control/0";
    private const string Apu = "/gpu-amd/3/control/0";

    // The card, two alike cards whose PnP strings stop short of their instance, and a GPU ADLX does not list.
    private static readonly IReadOnlyList<AmdControl> Lhm =
    [
        new(@"PCI\VEN_1002&DEV_744C&SUBSYS_0E3B1002&REV_C8", Card, "GPU Fan"),
        new(@"PCI\VEN_1002&DEV_73BF&SUBSYS_0E3A1002&REV_C1", Twins, "GPU Fan"),
        new(@"PCI\VEN_1002&DEV_1638&SUBSYS_00000000&REV_00", Apu, "GPU Fan"),
    ];

    // The binding over a fake of ADLX's tables, as its C headers lay them out, which starts nothing until woken: no driver's
    // ADLX, or one older than 1.4, leaves every control to the library before any line; a newer one keeps them from it until
    // ADLX starts, which may fail first, then offers the GPU the library names alone, and leaves to the library one two alike
    // GPUs claim; its ranges, defaults, curve, automatic tuning and checks read, its writes land, and ADLX's results map to
    // the seam's. An orphan's result, from a write or while ADLX starts, keeps the card listed, answering it, calling nothing
    // more, until ADLX starts again. A control freed for Overdrive 5 before a start, across an orphan's, is never taken, and
    // one ADLX tunes is never freed. Every slot it calls is the one the headers name, each object it took is released, once,
    // and what the child says of it is cut to what the host reads.
    [Fact]
    public void TheBindingCallsTheSlotsAdlxsHeadersLayOut()
    {
        var time = new FakeTimeProvider();
        using var adlx = new FakeAdlx("1.3");
        using (var old = new AdlxFans(() => adlx.Exports, () => Lhm, time, new AdlxNews()))
        using (var absent = new AdlxFans(() => null, () => Lhm, time, new AdlxNews()))
        {
            Assert.Equal((false, false), (old.MayTune(Card), absent.MayTune(Card)));
            old.Wake();
            Assert.Empty(old.Cards());
        }

        adlx.Version = "1.4";
        using (var freed = new AdlxFans(() => adlx.Exports, () => Lhm, time, new AdlxNews()))
        {
            freed.Free(Card);
            adlx.OrphanOn = "Pnp";
            freed.Wake();
            time.Advance(AdlxFans.Again);
            Assert.Equal((0, false), (freed.Cards().Count, freed.MayTune(Card)));
        }

        adlx.FailStarts = 1;
        var news = new AdlxNews();
        var fans = new AdlxFans(() => adlx.Exports, () => Lhm, time, news);
        Assert.Equal((0, 2, true), (fans.Cards().Count, adlx.Started, fans.MayTune(Apu)));
        fans.Wake();
        Assert.Equal((0, 3, true), (fans.Cards().Count, adlx.Started, fans.MayTune(Apu)));
        time.Advance(AdlxFans.Again);
        var card = Assert.Single(fans.Cards());
        fans.Free(Card);
        Assert.Equal((Adlx14, Card, "GPU Fan", new CardRanges(20, 100)), (adlx.Asked, card.Control, card.Name, card.Ranges));
        Assert.Equal((true, false, false, false), (fans.MayTune(Card), fans.MayTune(Twins), fans.MayTune(Apu), fans.MayTune("/gpu-nvidia/0/control/0")));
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

        Assert.Equal(AdlxResult.Orphan, Assert.Single(fans.Cards()).Read().Result);
        adlx.OrphanOn = "Pnp";
        time.Advance(AdlxFans.Again);
        Assert.Equal(AdlxResult.Orphan, Assert.Single(fans.Cards()).Write(curve));
        time.Advance(AdlxFans.Again);
        Assert.Same(card, Assert.Single(fans.Cards()));
        Assert.Equal(AdlxResult.Ok, card.Read().Result);
        fans.Dispose();
        Assert.Equal((6, 5, 0, 0), (adlx.Started, adlx.Terminated, adlx.Wrong, adlx.Held));
        var longest = new string('c', AdlxSaid.LongestAbout);
        news.Card(AdlxSaying.NotBack, longest + "c", AdlxSaid.Largest + 1);
        news.Card(AdlxSaying.Taken, Card, -1);
        Assert.Equal(
            [(AdlxSaying.NotStarted, null, 3), (AdlxSaying.Started, null, 1), (AdlxSaying.Orphaned, null, 0), (AdlxSaying.NotStarted, "Orphan", 0),
                (AdlxSaying.Started, null, 1), (AdlxSaying.NotBack, longest, AdlxSaid.Largest), (AdlxSaying.Taken, Card, 0)],
            news.Take()!.Select(said => (said.Said, said.About, said.Number)));
        Enumerable.Range(0, AdlxSaid.Most + 1).ToList().ForEach(_ => news.Card(AdlxSaying.Defaults, Card));
        Assert.Equal(AdlxSaid.Most, news.Take()!.Count);
    }
}
