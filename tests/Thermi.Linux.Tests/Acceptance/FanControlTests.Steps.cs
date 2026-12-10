using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Fans;
using Thermi.Core.Pipe;
using Thermi.Sensors.Linux.Fans;
using Thermi.Sensors.Linux.Kernel;
using Thermi.Sensors.Linux.Reading;
using Thermi.Sensors.Linux.Serving;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// The service's fans in the test's own process, over the same writable tree as A7's: its seconds stepped by a clock of the
/// test's, its switch a file of the test's, and the units running a folder of the test's.
/// </summary>
public sealed partial class FanControlTests
{
    // Every header's pwmN_enable and pwmN: held at 60 %; given back, the automatic one keeping the last duty thermi wrote; and at 100 %.
    private const string Held = "1 153 1 153 1 153";

    private const string Back = "5 153 1 200 1 255";

    private const string Full = "1 255 1 255 1 255";

    // Given back after a calibration, the automatic header keeping the last duty it tried.
    private const string Calibrating = "^5 [0-9]+ 1 200 1 255$";

    // The start gives back what a crashed run of this boot held and clears an earlier boot's mark, writing nothing; control
    // on holds every header at 60 %, a socket's client reads and asks, a person's choice and "Run fans at full" are set, a
    // resume and a renumbered hwmonN have them set again, a known fan program and control off give them back, and a
    // calibration that finds no fan following any header gives each back to the board, as the stop does after it; then
    // steps that keep failing and the service's failure give back, as the unit's stop does after a death, and a folder
    // others may change holds every header at 100 %.
    [Fact(Timeout = Bound.Test)]
    public async Task LinuxStepsHoldWhatTheRulesSayAndGiveItBack()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var run = new Steps(session.Home);
        using (var fans = run.Control())
        {
            Assert.Equal("5 100 1 200 1 10", run.Modes());
            Assert.All(run.Store.Read()!.Fans, fan => Assert.Null(fan.Held));
            run.Until(fans, Held);
            Assert.All(run.Store.Read()!.Fans, fan => Assert.NotNull(fan.Held?.Found));
            await TalkAsync(run, fans, cancel);
            Chosen(run, fans);
            WokeAndRenumbered(run, fans);
            ProgramAndSwitch(run, fans);
            Calibrated(run, fans);
            Assert.True(fans.Stop());
            Assert.Matches(Calibrating, run.Modes());
        }

        run.Chose60();
        await FailedAsync(run, cancel);
        await DiedAsync(session, run, cancel);
    }

    // A client of the fans' door reads, sends what is no message, and asks a fan's duty, which only a caller logind places
    // at this PC may; a ninth connection of the same user's is closed unanswered.
    private static async Task TalkAsync(Steps run, FanControl fans, CancellationToken cancel)
    {
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(Path.Combine(run.Folder, Systemd.FansSocket)));
        listener.Listen();
        Assert.True(Systemd.IsFans(listener));
        Assert.Empty(Systemd.Sockets());
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var door = new FansSocket(listener, fans.Answer, run.Time, run.Said.Enqueue).RunAsync(stop.Token);
        var clients = new List<Socket>();
        try
        {
            for (var each = 0; each <= FansSocket.PerUser; each++)
            {
                clients.Add(new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified));
                await clients[^1].ConnectAsync(listener.LocalEndPoint!, cancel);
            }

            await AskedAsync(run, clients[0], cancel);
            Assert.Equal(0, await clients[^1].ReceiveAsync(new byte[16], cancel));
        }
        finally
        {
            clients.ForEach(client => client.Dispose());
            await stop.CancelAsync();
            await door;
        }
    }

    private static async Task AskedAsync(Steps run, Socket client, CancellationToken cancel)
    {
        await using var stream = new NetworkStream(client, ownsSocket: false);
        using var lines = new StreamReader(stream, Encoding.UTF8);
        var set = new FanMessage(FanMessageKind.Set) { Control = run.Controls[2], Choice = Fixed(80) };
        await stream.WriteAsync(Encoding.UTF8.GetBytes($"{new FanMessage(FanMessageKind.Read).Write()}\nthermi\n{set.Write()}\n"), cancel);

        var read = FanView.Read((await lines.ReadLineAsync(cancel))!)!;
        Assert.True(read.On);
        Assert.Equal<string>(run.Controls, read.Fans.Select(fan => fan.Id));
        Assert.Equal(FanDoor.Refused(FanMessageRefusal.Malformed), await lines.ReadLineAsync(cancel));
        var asked = (await lines.ReadLineAsync(cancel))!;
        Assert.True(
            asked == FanDoor.Refused(FanMessageRefusal.ReadsOnly) || FanView.Read(asked)?.Fans.Single(fan => fan.Id == run.Controls[2]).Choice == Fixed(80),
            asked);
    }

    // A person's choice, then "Run fans at full" for a minute, and a pump asked of a fan the chip does not offer, which changes nothing.
    private static void Chosen(Steps run, FanControl fans)
    {
        fans.Answer(new FanMessage(FanMessageKind.Set) { Control = run.Controls[2], Choice = Fixed(80) });
        run.Until(fans, "1 153 1 153 1 204");
        fans.Answer(new FanMessage(FanMessageKind.Full) { Minutes = 1 });
        run.Seconds(fans, 2);
        Assert.Equal(Full, run.Modes());
        run.Seconds(fans, 60);
        run.Until(fans, "1 153 1 153 1 204");
        var view = fans.Answer(new FanMessage(FanMessageKind.Pump) { Control = "/nct6798/elsewhere/control/0" });
        Assert.DoesNotContain(view.Fans, fan => fan.Pump);
        fans.Answer(new FanMessage(FanMessageKind.Set) { Control = run.Controls[2], Choice = Fixed(60) });
        run.Until(fans, Held);
    }

    // The PC sleeps, its chip waking in its own mode, which is set again once the service waited; then the chip's driver
    // reloads as hwmon9, where every header is held again by its device.
    private static void WokeAndRenumbered(Steps run, FanControl fans)
    {
        run.Woke();
        run.Seconds(fans, 3);
        Assert.Equal("5 153 5 153 5 153", run.Modes());
        run.Seconds(fans, 3);
        Assert.Equal(Held, run.Modes());

        run.Renumber("hwmon9");
        run.Until(fans, Held);
    }

    // "Calibrate fans" runs each offered header in turn, whose speed the recorded fans never follow: each is offered no
    // more, and goes back to the board, its mark cleared by the next second.
    private static void Calibrated(Steps run, FanControl fans)
    {
        run.Switch(on: true, calibration: 1);
        int Ended()
        {
            return run.Said.Count(line => line.StartsWith("thermi calibrated ", StringComparison.Ordinal));
        }

        for (var second = 0; second < 1200 && Ended() < run.Controls.Count; second++)
        {
            run.Seconds(fans, 1);
        }

        run.Seconds(fans, 1);
        Assert.Equal(run.Controls.Count, Ended());
        Assert.Equal(1, run.Store.Calibrated());
        Assert.All(run.Store.Read()!.Fans, fan => Assert.Equal((false, null), (fan.Calibration?.Offered, fan.Held)));
        Assert.Matches(Calibrating, run.Modes());
    }

    // fancontrol's unit runs, then ends; then an administrator turns control off, and on again.
    private static void ProgramAndSwitch(Steps run, FanControl fans)
    {
        var unit = Path.Combine(run.Units, "invocation:fancontrol.service");
        File.WriteAllText(unit, "");
        run.Until(fans, Back);
        Assert.Equal("fancontrol.service", fans.Answer(new FanMessage(FanMessageKind.Read)).Program);
        File.Delete(unit);
        run.Until(fans, Held);

        run.Switch(on: false);
        run.Seconds(fans, 1);
        Assert.Equal(Back, run.Modes());
        Assert.False(fans.Answer(new FanMessage(FanMessageKind.Read)).On);
        run.Switch(on: true);
        run.Until(fans, Held);
    }

    // The fans' thread steps each second of the clock; steps that fail for 5 s give every fan back, steps that complete
    // again hold every fan again, the ones found in their manual mode too, and the service's failure gives them back for good.
    private static async Task FailedAsync(Steps run, CancellationToken cancel)
    {
        using var fans = run.Control();
        using var stepped = new SemaphoreSlim(0);
        using var advanced = new SemaphoreSlim(0);
        using var gaveUp = new SemaphoreSlim(0);
        var failing = new StrongBox<bool>();
        var wait = new StrongBox<int>();
        using (new FanLoop(run.Time, () => Step(fans, failing, stepped, advanced, wait), _ => stepped.Release(), () => { fans.Unstepped(); gaveUp.Release(); }))
        {
            async Task Seconds(int count, string? until = null)
            {
                for (var second = 0; second < count && run.Modes() != until; second++)
                {
                    run.Time.Advance(TimeSpan.FromSeconds(1));
                    _ = Interlocked.Exchange(ref wait.Value, 0) == 1 && advanced.Release() >= 0;
                    Assert.True(await stepped.WaitAsync(Bound.Line, cancel));
                }
            }

            await Seconds(30, Held);
            Assert.Equal(Held, run.Modes());
            failing.Value = true;
            await Seconds((int)FanLoop.Silence.TotalSeconds + 1);
            Assert.True(await gaveUp.WaitAsync(Bound.Line, cancel));
            Assert.Equal(Back, run.Modes());
            failing.Value = false;
            await Seconds(30, Held);
            Assert.Equal(Held, run.Modes());
            _ = Interlocked.Exchange(ref wait.Value, 0) == 1 && advanced.Release() >= 0;
        }

        fans.Failed(new InvalidOperationException("A test's failure."));
        Assert.Equal(Back, run.Modes());
        run.Seconds(fans, 2);
        Assert.Equal(Back, run.Modes());
    }

    // A step that completes returns only once the test's clock moved on, as a slow runner's thread may.
    private static void Step(FanControl fans, StrongBox<bool> failing, SemaphoreSlim stepped, SemaphoreSlim advanced, StrongBox<int> wait)
    {
        if (Volatile.Read(ref failing.Value))
        {
            throw new IOException("A test's failing second.");
        }

        fans.Step();
        Volatile.Write(ref wait.Value, 1);
        stepped.Release();
        _ = advanced.Wait(Bound.Line);
    }

    // A run that held dies with no stop: the unit's stop, thermi-sensors --give-back, gives back from the marks; one whose
    // fans.json cannot be read sets every header to 100 %, as does a run whose folder others may change; and the switch's
    // verbs refuse a user who is not root.
    private static async Task DiedAsync(OwnSession session, Steps run, CancellationToken cancel)
    {
        using (var died = run.Control())
        {
            run.Until(died, Held);
        }

        var sensors = Built.Program("thermi-sensors");
        var unit = new Dictionary<string, string> { ["STATE_DIRECTORY"] = run.State };
        Assert.Equal(0, (await session.RunAsync(sensors, ["--give-back", "--root", run.Root], unit, cancel)).Exit);
        Assert.Equal(Back, run.Modes());
        Assert.All(run.Store.Read()!.Fans, fan => Assert.Null(fan.Held));

        await File.WriteAllTextAsync(run.Store.Path, "{", cancel);
        Assert.Equal(1, (await session.RunAsync(sensors, ["--give-back", "--root", run.Root], unit, cancel)).Exit);
        Assert.Equal(Full, run.Modes());

        run.AsFound();
        File.SetUnixFileMode(run.State, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
        using (var open = run.Control())
        {
            Assert.Equal(Full, run.Modes());
            Assert.All(open.Answer(new FanMessage(FanMessageKind.Read)).Fans, fan => Assert.Equal(FanState.NoWayBack, fan.State));
            Assert.True(open.Stop());
        }

        Assert.False(Environment.IsPrivilegedProcess);
        Assert.Equal(2, (await session.RunAsync(sensors, ["fans", "on"], cancel: cancel)).Exit);
    }

    private static FanChoice Fixed(double duty) => new() { Mode = FanMode.Fixed, Duty = duty };

    /// <summary>
    /// A7's tree in a folder of the test's, with what a run that crashed in this boot left: header 2 held at 60 %, marked as
    /// found manual at 200, and header 1 marked in an earlier boot; and the service's folder, its switch and the units running.
    /// </summary>
    private sealed class Steps
    {
        private readonly string _switch;
        private readonly IReadOnlyList<PwmHeader> _headers;
        private string _chip = "hwmon0";

        public Steps(string home)
        {
            Folder = home;
            Root = Path.Combine(home, "tree");
            var headers = _headers = WritableTree(Root);
            Controls = [.. headers.Select(header => header.Control)];
            State = Directory.CreateDirectory(Path.Combine(home, "state"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
            Store = new FansStore(State);
            Units = Directory.CreateDirectory(Path.Combine(home, "units")).FullName;
            _switch = Path.Combine(home, "fans");
            Switch(on: true);
            var boot = File.ReadAllText(Path.Combine(Root, "0", "proc", "sys", "kernel", "random", "boot_id")).Trim();
            var crashed = HeldAt60(headers)
                .Held(Controls[0], new FanMark("an earlier boot") { Found = Mode(headers[0], 5, 100) })
                .Held(Controls[1], new FanMark(boot) { Found = Mode(headers[1], 1, 200) });
            Assert.True(Store.Write(crashed));
            File.WriteAllText(Path.Combine(Chip, "pwm2"), "153\n");
        }

        public string Folder { get; }

        public string Root { get; }

        public IReadOnlyList<string> Controls { get; }

        public string State { get; }

        public FansStore Store { get; }

        public string Units { get; }

        public FakeTimeProvider Time { get; } = new();

        public ConcurrentQueue<string> Said { get; } = [];

        private string Chip => Path.Combine(Root, "0", "sys", "class", "hwmon", _chip);

        /// <summary>The service's fans as its start leaves them, over the tree as it is now.</summary>
        public FanControl Control()
        {
            var kernel = new RecordedKernel(Root);
            var sensors = new LinuxSensors(kernel);
            var fans = new FanControl(new FanParts(kernel, Store, Time, Said.Enqueue)
            {
                Read = _ => Task.FromResult(sensors.Read()),
                Running = () => FanPrograms.Running(Units),
                Switch = () => FanSwitchFile.Read(_switch),
            });
            fans.Start();
            return fans;
        }

        public void Seconds(FanControl fans, int count)
        {
            for (var second = 0; second < count; second++)
            {
                Time.Advance(TimeSpan.FromSeconds(1));
                fans.Step();
            }
        }

        // The rules may watch a few seconds before they hold or give back a fan.
        public void Until(FanControl fans, string modes)
        {
            for (var second = 0; second < 30 && Modes() != modes; second++)
            {
                Seconds(fans, 1);
            }

            var now = Modes();
            Assert.True(now == modes, $"The headers read {now}, not {modes}, after the service said:\n{string.Join('\n', Said.TakeLast(12))}");
        }

        public string Modes() => string.Join(' ', Enumerable.Range(1, Found.Length)
            .SelectMany(index => new[] { $"pwm{index}_enable", $"pwm{index}" })
            .Select(file => File.ReadAllText(Path.Combine(Chip, file)).Trim()));

        public void Switch(bool on, int calibration = 0)
        {
            File.WriteAllText(_switch, FanSwitchFile.Text(new FanSwitchValues(on, calibration)));
            File.SetUnixFileMode(_switch, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        // The boot's clock runs 10 s ahead of the monotonic one, as after a sleep, and the chip woke in its automatic mode.
        public void Woke()
        {
            var uptime = Path.Combine(Root, "0", "proc", "uptime");
            var up = double.Parse(File.ReadAllText(uptime).Split(' ')[0], CultureInfo.InvariantCulture);
            File.WriteAllText(uptime, string.Create(CultureInfo.InvariantCulture, $"{up + 10:F2} 0.00\n"));
            for (var index = 1; index <= Found.Length; index++)
            {
                File.WriteAllText(Path.Combine(Chip, $"pwm{index}_enable"), "5\n");
            }
        }

        public void Renumber(string chip)
        {
            Directory.Move(Chip, Path.Combine(Root, "0", "sys", "class", "hwmon", chip));
            var links = Path.Combine(Root, "0", KernelJson.LinksFile);
            File.WriteAllText(links, File.ReadAllText(links).Replace($"/hwmon/{_chip}/", $"/hwmon/{chip}/", StringComparison.Ordinal));
            _chip = chip;
        }

        /// <summary>Every fan at a fixed 60 % again, as calibrated before, none held.</summary>
        public void Chose60() => Assert.True(Store.Write(HeldAt60(_headers)));

        /// <summary>Each header back in the mode it was found in.</summary>
        public void AsFound()
        {
            for (var index = 1; index <= Found.Length; index++)
            {
                File.WriteAllText(Path.Combine(Chip, $"pwm{index}_enable"), Found[index - 1].Enable);
                File.WriteAllText(Path.Combine(Chip, $"pwm{index}"), Found[index - 1].Pwm);
            }
        }

        private static FoundMode Mode(PwmHeader header, int enable, int pwm) => new(header.Device, header.Chip, header.Index, enable, pwm);
    }
}
