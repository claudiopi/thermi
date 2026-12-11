extern alias sensors;

using System.Text;
using sensors::Thermi.Sensors.Windows.Gpus.Adlx;
using Thermi.Core.Fans;
using Thermi.Core.Sensors.Children;
using Thermi.Windows.Commands;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>AMD's cards whose fan ADLX tunes, which the service holds through the GPUs' child over a fake of ADLX.</summary>
public sealed partial class FanControlTests
{
    // A card ADLX tunes, its fan at 60 %, never touched through Overdrive 5, which waits for its calibration while fan
    // control is off, before ADLX answered: first, under AMD Software's automatic tuning, it is offered but held only once
    // the person said yes, which an agent's full speed is not, and only once its found curve reads, then reset to factory
    // once before its first curve, and after the host's death with fans.json unread and ADLX down, given back through ADLX
    // once it is up; later, turned on with a calibration, which leaves the card alone, each duty goes out as a curve never under the safety
    // ramp, Zero RPM off, written only as it changes, and a give-back that does not read back keeps the card held until one
    // does; died, the give-back child writes back the curve thermi found, and after the host's death and a restart of the
    // PC the mark still stands, and the card's defaults go back where the found curve is no longer valid; taken, AMD
    // Software's edit of the curve, or its automatic tuning on again, lets the card go, writing nothing, and its next curve asks again;
    // signed out, the card goes back while ADLX answers, or keeps thermi's curve and its mark until the next sign-in.
    [Theory]
    [InlineData("first")]
    [InlineData("later")]
    [InlineData("died")]
    [InlineData("taken")]
    [InlineData("signed out")]
    public void AmdGpusAskBeforeTheirFirstCurve(string row)
    {
        using var pc = Pc.Intel();
        var autoTuned = row is "first" or "died";
        var card = new AdlxCard { AutoTuning = autoTuned };
        using var gpus = new GpusChild(pc.Time, "GpuAmd", card);
        (pc.Coolers, pc.Reading, pc.Unread) = (gpus.Host, read => { gpus.Read(read); card.Reading(read); }, gpus.Unread);
        pc.Run();
        Assert.Null(Viewed(pc).Floor);
        Assert.Equal(0, FanVerbs.Run(row == "later" ? FanVerbs.Calibrate : FanVerbs.On, pc.Elevated));
        _ = Calibrations(pc, gpus).Count();
        Cooler(pc, 60);
        if (row == "first")
        {
            pc.Service.Answer(new FanMessage(FanMessageKind.Full));
        }

        Steps(pc, gpus, 3);
        Assert.Equal(60, pc.Store.Read()!.Find(GpuControl)?.Choice.Duty);
        Assert.Equal((0, 0, null), (card.Writes, card.Resets, pc.Store.Read()!.Find(GpuControl)?.Calibration));
        Assert.Equal((null, autoTuned ? FanAsk.Factory : FanAsk.Custom), (CardMark(pc), Viewed(pc).Ask));
        card.ReadFails = row == "first" ? 1 : 0;
        Agree(pc);
        Steps(pc, gpus, 4);
        Assert.False(card.Fans.ZeroRpm);
        Assert.True(CardMark(pc)?.Card?.Same(AdlxCard.Person));
        Assert.Equal((autoTuned ? 1 : 0, null), (card.Resets, Viewed(pc).Ask));
        if (row == "later")
        {
            Later(pc, gpus, card);
        }
        else if (row == "died")
        {
            AdlxDied(pc, gpus, card);
        }
        else if (row == "taken")
        {
            AdlxTaken(pc, gpus, card);
        }
        else if (row == "signed out")
        {
            AdlxSignedOut(pc, gpus, card);
        }
        else
        {
            AdlxUnread(pc, gpus, card);
        }

        Assert.Equal((0, 0), (gpus.Card.Sets, gpus.Card.Defaults));
    }

    private static void Later(Pc pc, GpusChild gpus, AdlxCard card)
    {
        Cooler(pc, 40);
        Steps(pc, gpus, 8);
        var curve = card.Fans.Curve;
        Assert.Equal(40, curve[0].Duty, 0.5);
        Assert.All(curve.Zip(curve.Skip(1)), pair =>
            Assert.True(pair.First.Duty >= FanCurves.Ramp(card.Ranges.MinSpeed, pair.Second.Temperature, PartLimits.Card("GpuAmd")) - 0.01));
        Assert.Equal(100, curve[^1].Duty);
        var writes = card.Writes;
        Steps(pc, gpus, 5);
        Assert.Equal(writes, card.Writes);

        card.WriteFails = 1;
        Cooler(pc, 0);
        Steps(pc, gpus, 2);
        Assert.NotNull(CardMark(pc));
        Steps(pc, gpus, 2);
        Assert.True(card.Fans.Same(AdlxCard.Person));
        Assert.Null(CardMark(pc));
    }

    // The give-back child writes the found curve back, never a reset; held again after the rest, then the host dies and the
    // PC restarts with a driver whose ranges the found curve is out of, its ADLX down until a sign-in: the mark outlives
    // both, no writer touches the card meanwhile, and the card's defaults are the first write once ADLX is up.
    private static void AdlxDied(Pc pc, GpusChild gpus, AdlxCard card)
    {
        gpus.Last.Crash();
        Steps(pc, gpus, 2);
        Assert.True(gpus.Last.GivesBack);
        Assert.True(card.Fans.Same(AdlxCard.Person));
        Steps(pc, gpus, 1);
        Assert.Null(CardMark(pc));
        Steps(pc, gpus, 160);
        Assert.False(card.Fans.ZeroRpm);
        gpus.HostDies(pc, () => (pc.Boot, card.Ranges, card.Down) = ("the next boot", card.Ranges with { MaxSpeed = 95 }, true));
        var writes = card.Writes;
        Steps(pc, gpus, 3);
        Assert.Equal((true, writes, true), (gpus.Last.GivesBack, card.Writes, CardMark(pc) is not null));
        card.Down = false;
        Steps(pc, gpus, 160);
        Assert.True(card.Written[writes].Same(card.Defaults));
        Assert.Equal(1, card.Resets);
    }

    // The host dies and fans.json reads no more, ADLX down: neither the give-back child nor the next one, before ADLX
    // answers, can tell whose the card is, so it goes back through ADLX once it does, to its defaults, never Overdrive 5's,
    // though the next child offered an NVIDIA card beside it, which it adopted first; and so does an AMD card beside it that
    // ADLX does not tune, through Overdrive 5, offered only once ADLX answers.
    private static void AdlxUnread(Pc pc, GpusChild gpus, AdlxCard card)
    {
        gpus.HostDies(pc, () =>
        {
            card.Down = true;
            card.Overdrive.Add(OverdriveControl);
            gpus.Beside.Add(("/gpu-nvidia/1/control/1", "GpuNvidia", new NvidiaCard()));
            gpus.Beside.Add((OverdriveControl, AdlxCoolers.Kind, new NvidiaCard()));
            pc.Unreadable();
        });
        for (var second = 0; second < 160 && gpus.Last is not { Exit: null, GivesBack: false }; second++)
        {
            Steps(pc, gpus, 1);
        }

        Steps(pc, gpus, 3);
        card.Down = false;
        Steps(pc, gpus, 5);
        Assert.True(card.Fans.Same(card.Defaults));
        Assert.True(gpus.Beside[1].Card.Defaults > 0);
    }

    // AMD Software's edit, then its automatic tuning on again: each lets the card go as it stands, and the next curve asks.
    private static void AdlxTaken(Pc pc, GpusChild gpus, AdlxCard card)
    {
        var edited = AdlxCard.Person with { ZeroRpm = false };
        card.Edit(edited);
        Steps(pc, gpus, 4);
        Assert.Null(CardMark(pc));
        Assert.Equal(FanState.Taken, Viewed(pc).State);
        Cooler(pc, 70);
        Steps(pc, gpus, 3);
        Assert.True(card.Fans.Same(edited));
        Assert.Equal(FanAsk.Custom, Viewed(pc).Ask);

        Agree(pc);
        Steps(pc, gpus, 3);
        var held = card.Fans;
        Assert.Equal(70, held.Curve[0].Duty, 0.5);
        card.AutoTuning = true;
        Cooler(pc, 80);
        Steps(pc, gpus, 4);
        Assert.Null(CardMark(pc));
        Assert.Equal(FanState.Taken, Viewed(pc).State);
        Assert.True(card.Fans.Same(held));
        Assert.Equal(0, card.Resets);
    }

    // The last person signs out while ADLX still answers: the card goes back to what was found, and a sign-in holds it again.
    // Then once ADLX is down: the card keeps thermi's curve and its mark, and the next sign-in writes the found curve back
    // before thermi's.
    private static void AdlxSignedOut(Pc pc, GpusChild gpus, AdlxCard card)
    {
        pc.Service.SignedIn(false);
        Steps(pc, gpus, 3);
        Assert.True(card.Fans.Same(AdlxCard.Person));
        Assert.Null(CardMark(pc));
        pc.Service.SignedIn(true);
        Steps(pc, gpus, 3);
        var held = card.Fans;
        Assert.False(held.ZeroRpm);
        Assert.NotNull(CardMark(pc));

        card.Down = true;
        pc.Service.SignedIn(false);
        Steps(pc, gpus, 3);
        var writes = card.Writes;
        Steps(pc, gpus, 3);
        Assert.Equal((writes, true, true), (card.Writes, card.Fans.Same(held), CardMark(pc) is not null));
        card.Down = false;
        pc.Service.SignedIn(true);
        Steps(pc, gpus, 3);
        Assert.True(card.Written[writes].Same(AdlxCard.Person));
        Assert.True(card.Fans.Same(held));
    }

    private const string OverdriveControl = "/gpu-amd/1/control/1";

    private static FanMark? CardMark(Pc pc) => pc.Store.Read()!.Find(GpuControl)?.Held;

    // As the page will send the person's yes, through the door's parse.
    private static void Agree(Pc pc) =>
        pc.Service.Answer(FanMessage.Parse(Encoding.UTF8.GetBytes(new FanMessage(FanMessageKind.Agree) { Control = GpuControl }.Write())).Message!);

    private static FanViewFan Viewed(Pc pc) => pc.Service.Answer(new FanMessage(FanMessageKind.Read)).Fans.Single(fan => fan.Id == GpuControl);

    // A calibration's seconds, from the verb's to the last fan's end, each with the fan it calibrates then.
    private static IEnumerable<FanCalibrating> Calibrations(Pc pc, GpusChild gpus)
    {
        for (var second = 0; second < 900; second++)
        {
            Steps(pc, gpus, 1);
            if (pc.Service.Answer(new FanMessage(FanMessageKind.Read)).Calibrating is { } calibrating)
            {
                yield return calibrating;
            }
            else if (second >= 1)
            {
                yield break;
            }
        }
    }

    // Each second once every child alive read every line the host wrote it.
    private static void Steps(Pc pc, GpusChild gpus, int seconds)
    {
        for (var second = 0; second < seconds; second++)
        {
            pc.Seconds(1);
            gpus.Caught();
        }
    }

    /// <summary>
    /// An AMD card's fan as ADLX tunes it: a curve and Zero RPM within its ranges, kept in whole degrees and percents, which
    /// outlive the process that set them; a write AMD Software's automatic tuning refuses until a reset to factory, which
    /// resets the curve too; and reads and writes that fail when told to. Or a card ADLX does not tune, which Overdrive 5 sets.
    /// </summary>
    private sealed class AdlxCard : IAdlxCard
    {
        private readonly Lock _lock = new();
        private CardFans _fans = Person;
        private bool _autoTuning;

        /// <summary>The person's own curve in AMD Software, as thermi finds it.</summary>
        public static CardFans Person { get; } = Curve(zeroRpm: true, (30, 25), (50, 35), (65, 50), (80, 75), (95, 100));

        public string Control => GpuControl;

        public string Name => "GPU Fan";

        public bool AutoTuning
        {
            get => Locked(() => _autoTuning);
            set => Locked(() => _autoTuning = value);
        }

        public CardRanges Ranges { get; set; } = new(20, 100);

        public CardFans Defaults { get; } = Curve(zeroRpm: true, (40, 20), (55, 30), (70, 45), (85, 70), (95, 90));

        /// <summary>How many of the next reads fail.</summary>
        public int ReadFails { get; set; }

        /// <summary>How many of the next writes fail, writing nothing.</summary>
        public int WriteFails { get; set; }

        public CardFans Fans => Locked(() => _fans);

        /// <summary>Each write that landed, in order.</summary>
        public List<CardFans> Written { get; } = [];

        public int Writes => Locked(() => Written.Count);

        public int Resets { get; private set; }

        /// <summary>Whether ADLX tunes the card's fan; otherwise only Overdrive 5 sets it.</summary>
        public bool Tunes { get; set; } = true;

        /// <summary>ADLX is down, as before anyone signs in: it answers for no card, so the card's control may yet be ADLX's.</summary>
        public bool Down { get; set; }

        /// <summary>The next process's ADLX: down, or up and tuning the card, as after a driver's update.</summary>
        public void Next(bool down) => (Down, Tunes) = down ? (true, Tunes) : (false, true);

        /// <summary>The cards a process whose ADLX answered lists.</summary>
        public IReadOnlyList<IAdlxCard> Cards() => Down || !Tunes ? [] : [this];

        /// <summary>Whether ADLX tunes, or may yet tune, the control, as the real one answers: every AMD GPU's, until ADLX answers.</summary>
        public bool MayTune(string control, bool answered) =>
            (control == GpuControl && (!answered || Down || Tunes)) || (Overdrive.Contains(control) && (!answered || Down));

        /// <summary>The controls of AMD's cards beside it that ADLX does not tune, which it may yet until it answers.</summary>
        public HashSet<string> Overdrive { get; } = new(StringComparer.Ordinal);

        public AdlxNews News { get; } = new();

        public CardRead Read() => Locked(() => Down ? new CardRead(AdlxResult.Orphan, null)
            : ReadFails-- > 0 ? new CardRead(AdlxResult.Failed, null) : new CardRead(AdlxResult.Ok, _fans));

        public bool IsValid(CardFans fans) => fans.Curve.All(point => point.Duty >= Ranges.MinSpeed && point.Duty <= Ranges.MaxSpeed);

        public AdlxResult Write(CardFans fans) => Locked(() =>
        {
            if (Down || _autoTuning)
            {
                return Down ? AdlxResult.Orphan : AdlxResult.ResetNeeded;
            }

            if (!IsValid(fans) || WriteFails-- > 0)
            {
                return AdlxResult.Failed;
            }

            var whole = fans.Curve.Select(point => new CurvePoint(Math.Round(point.Temperature), Math.Round(point.Duty)));
            _fans = fans with { Curve = [.. whole] };
            Written.Add(_fans);
            return AdlxResult.Ok;
        });

        public AdlxResult ResetToFactory() => Locked(() =>
        {
            if (Down)
            {
                return AdlxResult.Orphan;
            }

            (_autoTuning, _fans, Resets) = (false, Defaults, Resets + 1);
            return AdlxResult.Ok;
        });

        /// <summary>AMD Software's own edit of the curve.</summary>
        public void Edit(CardFans fans) => Locked(() => _fans = fans);

        /// <summary>The card's control reads its coolest point's speed, and its fan follows; Zero RPM stops it.</summary>
        public void Reading(Dictionary<string, double?> read)
        {
            var speed = Fans.ZeroRpm ? 0 : Fans.Curve[0].Duty;
            (read[GpuControl], read[GpuFan]) = (speed, 30 * speed);
        }

        private static CardFans Curve(bool zeroRpm, params (double Temperature, double Speed)[] points) =>
            new([.. points.Select(point => new CurvePoint(point.Temperature, point.Speed))], zeroRpm);

        private T Locked<T>(Func<T> read)
        {
            lock (_lock)
            {
                return read();
            }
        }
    }
}
