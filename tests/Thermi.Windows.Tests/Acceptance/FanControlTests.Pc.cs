extern alias sensors;

using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Fans;
using sensors::Thermi.Sensors.Windows.Fans.Board;
using sensors::Thermi.Sensors.Windows.Updates;
using Thermi.Core.Fans;
using Thermi.Core.Sensors;
using Thermi.Windows.Commands;
using Thermi.Windows.Tests.Sensors.Reading;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>A test PC whose service sets its board's fans, run after run.</summary>
public sealed partial class FanControlTests
{
    private const string BoardName = "A board of the tests";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    // EveryWayOutGivesTheFansBack's turns on while a fan program runs, then stops its service for thermi, as a person's
    // "Stop FanControl" does, and gives it back, which starts it as it started before.
    private static void ProgramRuns(Pc pc)
    {
        pc.Programs = ["FanControl.Service"];
        string? Program()
        {
            return pc.Service.Answer(new FanMessage(FanMessageKind.Read)).Program;
        }

        Assert.Equal(0, FanVerbs.Run(FanVerbs.Off, pc.Elevated));
        Assert.Equal(0, FanVerbs.Run(FanVerbs.On, pc.Elevated));
        pc.Seconds(1);
        Assert.Equal(("FanControl.Service", null), (Program(), pc.Duty(1)));
        Assert.Equal(0, FanVerbs.Run(FanVerbs.Off, pc.Elevated));
        pc.Seconds(2);
        Assert.Equal(0, FanVerbs.Run(FanVerbs.On, pc.Elevated));
        Assert.Equal("FanControl.Service", Program());
        pc.End();
        pc.Run();
        Assert.Equal(("FanControl.Service", null), (Program(), pc.Duty(1)));

        Assert.Equal(0, FanVerbs.Run(FanVerbs.Take, pc.Elevated));
        pc.Seconds(1);
        var taken = pc.Service.Answer(new FanMessage(FanMessageKind.Read));
        Assert.Equal((null, "FanControl.Service", "Manual", true), (taken.Program, taken.Taken, pc.Starts["FanControl.Service"], pc.Duty(1) is not null));

        // A taken service since uninstalled leaves the list, and one no fan program's is never started, whoever wrote it.
        pc.Starts["Spooler"] = "Automatic";
        pc.Values[FanSwitch.Taken] = $"{pc.Values[FanSwitch.Taken]};ArgusMonitor=Automatic;Spooler=Disabled";
        Assert.Equal(0, FanVerbs.Run(FanVerbs.GiveBack, pc.Elevated));
        Assert.Equal(("Automatic", null), (pc.Starts["Spooler"], pc.Values[FanSwitch.Taken]));
        pc.Seconds(1);
        var given = pc.Service.Answer(new FanMessage(FanMessageKind.Read));
        Assert.Equal(("FanControl.Service", null, "Automatic", null), (given.Program, given.Taken, pc.Starts["FanControl.Service"], pc.Duty(1)));
    }

    /// <summary>
    /// A recorded PC whose board's chip answers what the service sets: each header held reads back its duty, one in the
    /// board's mode its board's duty, each fan spins in a line with its header's duty and stops under 22 %, and the CPU reads
    /// <see cref="Cpu"/>. It runs one service at a time, each a process of its own with its library, over <c>fans.json</c>
    /// in a folder of the test's own, the switch's values as the elevated mode writes them, and this boot.
    /// </summary>
    private sealed class Pc : IDisposable
    {
        private readonly Snapshot _recorded;
        private readonly string _prefix;
        private readonly string _recordedChip;
        private readonly string? _maker;
        private readonly Func<Registers, IController?> _controller;
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("thermi-fans-");
        private readonly double[] _boardDuties;
        private SuperIO? _library;
        private bool _leftOpen;
        private bool _ended = true;

        private Pc(string recording, string prefix, string chip, string? maker, int headers, Func<Registers, IController?>? controller)
        {
            _recorded = TestRecordings.Read(recording);
            _prefix = prefix;
            _recordedChip = _recorded.Sensors.First(sensor => sensor.Id.StartsWith(prefix, StringComparison.Ordinal)).Hardware;
            Chip = chip;
            _maker = maker;
            _controller = controller ?? (_ => null);
            Registers = new Registers(headers);
            _boardDuties = [.. Enumerable.Range(0, headers).Select(header => Recorded(Control(header)) ?? 40)];
        }

        public string Chip { get; }

        /// <summary>The board's bus, a mutex of the test's own.</summary>
        public string Bus { get; } = @"Local\thermi-tests-" + Guid.NewGuid().ToString("N");

        public Registers Registers { get; }

        public FakeTimeProvider Time { get; } = new();

        public ListLogger Log { get; } = new();

        public Dictionary<string, object?> Values { get; } = new(StringComparer.Ordinal);

        public FansStore Store => new(_folder.FullName, new FolderAccess(_ => AdminsOnly, (_, _) => null, () => null));

        /// <summary>Whether the folder of <c>fans.json</c> is one only administrators change.</summary>
        public bool AdminsOnly { get; set; } = true;

        /// <summary>How many of the next opens of the board throw, as a library's may.</summary>
        public int Unopened { get; set; }

        /// <summary>How many of the next opens of the board miss its chip, as a library may.</summary>
        public int Missed { get; set; }

        public double Cpu { get; set; } = 50;

        /// <summary>Windows' id of this boot, which a restart of the PC changes.</summary>
        public string Boot { get; set; } = "this boot";

        public int Reads { get; private set; }

        public ManualResetEventSlim? Blocking { get; set; }

        public ManualResetEventSlim Blocked { get; } = new();

        /// <summary>The known fan programs running, by name: a process's by its file, a service's by its own.</summary>
        public string[] Programs { get; set; } = [];

        /// <summary>How each known fan program's service starts, as Windows names its start types.</summary>
        public Dictionary<string, string> Starts { get; } = new(StringComparer.Ordinal) { ["FanControl.Service"] = "Automatic" };

        /// <summary>The GPUs' coolers each next run reaches, through its GPUs' child.</summary>
        public IGpuCoolers? Coolers { get; set; }

        /// <summary>What each read of the sensors reads beyond the board, by sensor id, as the GPUs' child's line.</summary>
        public Action<Dictionary<string, double?>>? Reading { get; set; }

        /// <summary>The recorded sensors a read finds missing, as a GPU's while no GPUs' child reads it.</summary>
        public Func<string, bool> Unread { get; set; } = _ => false;

        public FanControl Service { get; private set; } = null!;

        /// <summary>The elevated mode's reach: the values it writes, and the control code, which the running service takes.</summary>
        public FanValues Elevated => new(name => Values.GetValueOrDefault(name), (name, value) => Values[name] = value, Service.SwitchChanged)
        {
            Text = (name, value) => Values[name] = value,
            Services = new PcServices(this),
        };

        /// <summary>Whether a run's library was closed, which restores what it saved at each header's first write.</summary>
        public bool Closed => _library?.Closed == true;

        /// <summary>The Intel desktop's ASUS board, its NCT6798D's headers 0 to 3, or the chip named as <paramref name="chip"/>.</summary>
        public static Pc Intel(string chip = "Nuvoton NCT6798D") => new(TestRecordings.IntelAdmin, "/lpc/nct6798d/0/", chip, "Asus", 4, null);

        /// <summary>The Ryzen desktop's Gigabyte board, its IT8689E's first three headers, and its second fan controller.</summary>
        public static Pc Gigabyte(Func<Registers, IController> controller) =>
            new(TestRecordings.Admin, "/lpc/it8689e/0/", "ITE IT8689E", "Gigabyte", 3, controller);

        public string Control(int header) => $"{_prefix}control/{header}";

        /// <summary>A header's duty as its chip runs it, or null in the board's own mode.</summary>
        public double? Duty(int header) => Registers.Mode[header] == Registers.Software ? Math.Round(Registers.Pwm[header] / 2.55) : null;

        /// <summary>Calibrates a header in <c>fans.json</c>, its fan starting from 25 %, or no fan's speed following it, with a choice.</summary>
        public void Calibrated(int header, FanChoice choice, bool fan = true)
        {
            var calibration = new CalibratedFan(Control(header), fan ? $"{_prefix}fan/{header}" : null)
            {
                Version = CalibratedFan.CurrentVersion,
                Start = fan ? 25 : null,
                Stop = fan ? 20 : null,
                Speeds = fan ? [new(25, Rpm(25)), new(100, Rpm(100))] : [],
                Chip = Chip,
                Board = BoardName,
            };
            Store.Write((Store.Read() ?? new FansFile()).Calibrated(calibration, CalibrationOutcome.Paired).Chose(Control(header), choice));
        }

        /// <summary>A run of the service as Windows starts it: a new process, with a new library of the chip.</summary>
        public void Run()
        {
            var controller = _controller(Registers);
            _library = new SuperIO(Registers, controller, Bus);
            (_leftOpen, _ended) = (false, false);
            var library = _library;
            Service = new FanControl(new FanParts(again => Board(library, again), () => new IsaBus(Bus), Store, () => Boot, Time, Log)
            {
                Read = _ => Task.FromResult(Read()),
                Running = Running,
                Value = name => Values.GetValueOrDefault(name),
                Write = (name, value) => Values[name] = value,
                Coolers = Coolers,
            });
            try
            {
                Service.Start();
            }
            catch (InvalidOperationException failed)
            {
                // The service's host hands a start's failure to the fans, which give every fan back.
                Service.Failed(failed);
            }
        }

        /// <summary>The run's process dies, its library's memory with it: nothing gives the fans back.</summary>
        public void Crash()
        {
            Service.Dispose();
            _ended = true;
        }

        /// <summary>The service stops, then its process ends, which closes the library unless the run left it open.</summary>
        public void End()
        {
            Service.Stop();
            Service.Dispose();
            _ended = true;
            if (!_leftOpen)
            {
                _library!.Close();
            }
        }

        /// <summary><c>fans.json</c> no longer parses, as after a hand edit or a disk that lost its data.</summary>
        public void Unreadable() => File.WriteAllText(Path.Combine(_folder.FullName, FansStore.Name), "{");

        /// <summary>From now, every write of <c>fans.json</c> fails, as a full disk's would; its reads still land.</summary>
        public void Unwritable() => Directory.CreateDirectory(Path.Combine(_folder.FullName, FansStore.Name + ".new"));

        /// <summary>Seconds of the fans' thread, as its timer wakes it.</summary>
        public void Seconds(int seconds)
        {
            for (var second = 0; second < seconds; second++)
            {
                Time.Advance(Second);
                Service.Step();
            }
        }

        public void Dispose()
        {
            if (!_ended)
            {
                Service.Dispose();
            }

            Blocked.Dispose();
            Registers.Dispose();
            _folder.Delete(recursive: true);
        }

        private static double Rpm(double duty) => duty < 22 ? 0 : 500 + (15 * duty);

        // The library finds the chip only where it takes the board's bus within 100 ms, as the real one does.
        private LhmFanBoard Board(SuperIO library, bool again)
        {
            lock (Registers.Order)
            {
                Registers.Order.Add(again ? "board again" : "board");
            }

            if (Unopened-- > 0)
            {
                throw new InvalidOperationException("A library of the tests that fails to open the board.");
            }

            var found = Missed-- <= 0 && SuperIO.Took(Bus, TimeSpan.FromMilliseconds(100), () => { });

            var sensors = Enumerable.Range(0, Registers.Mode.Length).Select(header => LibreFakes.Fake<ISensor>(new()
            {
                ["SensorType"] = SensorType.Control,
                ["Control"] = new LibraryControl(library, header),
                ["Identifier"] = new Identifier(Control(header).Split('/', StringSplitOptions.RemoveEmptyEntries)),
                ["Index"] = header,
                ["Name"] = $"Fan #{header + 1}",
            }));
            var chip = LibreFakes.Fake<IHardware>(new() { ["Name"] = Chip, ["HardwareType"] = HardwareType.SuperIO, ["Sensors"] = sensors.ToArray() });
            var board = LibreFakes.Fake<IHardware>(new() { ["Name"] = BoardName, ["SubHardware"] = found ? new[] { chip } : [] });
            return new LhmFanBoard(board, _maker, () => _leftOpen = true, _ => library);
        }

        private string[] Running()
        {
            if (Blocking is { } blocking)
            {
                Blocked.Set();
                blocking.Wait(TimeSpan.FromSeconds(30));
            }

            return Programs;
        }

        private Snapshot Read()
        {
            Reads++;
            lock (Registers.Order)
            {
                Registers.Order.Add("read");
            }

            var read = new Dictionary<string, double?>(StringComparer.Ordinal);
            for (var header = 0; header < Registers.Mode.Length; header++)
            {
                var duty = Duty(header) ?? _boardDuties[header];
                (read[Control(header)], read[$"{_prefix}fan/{header}"]) = (duty, Rpm(duty));
            }

            foreach (var cpu in new[] { "/intelcpu/0/temperature/18", "/lpc/nct6798d/0/temperature/0", "/amdcpu/0/temperature/2" })
            {
                read[cpu] = Cpu;
            }

            Reading?.Invoke(read);

            return new Snapshot([.. _recorded.Sensors.Where(sensor => !Unread(sensor.Id)).Select(sensor => sensor with
            {
                Value = read.TryGetValue(sensor.Id, out var value) ? value : sensor.Value,
                Hardware = sensor.Hardware == _recordedChip ? Chip : sensor.Hardware,
            })]);
        }

        private double? Recorded(string id) => _recorded.Sensors.FirstOrDefault(sensor => sensor.Id == id)?.Value;
    }

    /// <summary>The test PC's known fan programs' services, as Windows answers for them: those running are in its programs.</summary>
    private sealed class PcServices(Pc pc) : IFanServices
    {
        public IReadOnlyList<(string Name, string Start)> Running() =>
            [.. pc.Programs.Where(pc.Starts.ContainsKey).Select(name => (name, pc.Starts[name]))];

        // As Windows', a service it no longer has throws.
        public void Starts(string name, string start) => pc.Starts[Known(name)] = start;

        public bool Stop(string name)
        {
            pc.Programs = [.. pc.Programs.Where(each => each != name)];
            return true;
        }

        public void Start(string name) => pc.Programs = [.. pc.Programs, Known(name)];

        public bool Exists(string name) => pc.Starts.ContainsKey(name);

        private string Known(string name) => Exists(name) ? name : throw new InvalidOperationException($"No service {name}.");
    }
}
