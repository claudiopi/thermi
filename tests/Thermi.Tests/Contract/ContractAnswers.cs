using Thermi.Core.Agents;
using Thermi.Core.Bars;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Fans;
using Thermi.Core.Frames;
using Thermi.Core.Processes;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using static Thermi.Tests.Acceptance.Edited;

namespace Thermi.Tests.Contract;

/// <summary>The contract's documents as Core answers them, from every recording, which the schemas and the SDK must both read.</summary>
internal static class ContractAnswers
{
    // Every answer of status, read, sensors and watch the recordings make, one snapshot or many, and every way status ends.
    public static IEnumerable<(string Schema, string Json)> All()
    {
        string[] recordings = [TestRecordings.Admin, TestRecordings.NoAdmin, TestRecordings.IntelAdmin, TestRecordings.NetDisk];
        var config = new ThermiConfig();
        foreach (var snapshot in recordings.Select(TestRecordings.Read))
        {
            var withFan = Done(ItemEdits.UseCpuFan(config, 0, snapshot, snapshot.Sensors.Last(sensor => sensor.Type == "Fan").Id));
            yield return ("read", AgentJson.Write(AgentReads.Read([snapshot], withFan, [], HostOs.Windows) with { At = DateTimeOffset.UnixEpoch }));
            yield return ("read", AgentJson.Write(AgentReads.Read([snapshot], withFan, ["cpu.temperature", "item:nobody", "no.such.metric"], HostOs.Windows)));
            yield return ("sensors", AgentJson.Write(AgentViews.Sensors(snapshot, config, search: null, kinds: [])));
            yield return ("sensors", AgentJson.Write(AgentViews.Sensors(snapshot, config, "cpu", [SensorKind.Temperature, SensorKind.Fan])));
            var running = new AgentFacts(ServiceState.Running, Installed: true, Taken: false, snapshot, ConfigProblem.Missing);
            yield return ("status", AgentJson.Write(AgentStatus.Of(running)));
            yield return ("status", AgentJson.Write(AgentStatus.Of(running with { Settings = ConfigProblem.Locked("locked"), SensorsOnly = true })));
            yield return ("status", AgentJson.Write(AgentStatus.Of(running with { Os = HostOs.Linux, OverlayCannotShow = NoOverlayCause.Desktop })));
        }

        foreach (var series in new[] { TestRecordings.CpuLoad, TestRecordings.IntelCpuLoad }.Select(TestFiles.Series))
        {
            yield return ("read", AgentJson.Write(AgentReads.Read([.. series.Take(10)], config, [], HostOs.Windows)));
        }

        // Each problem the service can have, with a settings file that cannot be used, an overlay and a sensors-only install,
        // on Windows and on Linux, and a per-user install that is not running.
        (ServiceState State, bool Installed, bool Taken, bool SensorsOnly)[] services =
        [
            (ServiceState.Stopped, true, false, false), (ServiceState.Stale, true, false, false), (ServiceState.Stopped, true, true, false),
            (ServiceState.Stopped, false, false, true), (ServiceState.Stopped, true, false, true),
        ];
        foreach (var (state, installed, taken, sensorsOnly) in services)
        {
            var facts = new AgentFacts(state, installed, taken, Latest: null, ConfigProblem.Locked("locked"))
            {
                Overlay = !sensorsOnly,
                SensorsOnly = sensorsOnly,
            };
            yield return ("status", AgentJson.Write(AgentStatus.Of(facts)));
            yield return ("status", AgentJson.Write(AgentStatus.Of(facts with { Os = HostOs.Linux })));
        }

        var perUser = new AgentFacts(ServiceState.Stopped, Installed: false, Taken: false, Latest: null, ConfigProblem.Missing) { PerUser = true };
        yield return ("status", AgentJson.Write(AgentStatus.Of(perUser)));
        yield return ("status", AgentJson.Write(AgentStatus.Of(perUser with { PerUser = false, Installed = true, PipeDenied = true })));

        // The apps running: a game Windows knows, a marked app and one neither.
        AppName[] apps = [new("Game.exe", KnownGame: true), new("mpv.exe", KnownGame: false), new("Code.exe", KnownGame: false)];
        yield return ("apps", AgentJson.Write(AppsAnswer.Of(apps, new ThermiConfig { FpsApps = ["mpv"] })));

        // A report on Windows, with the command that copies the dumps, and one on Linux with cores and the names kept.
        var report = new ReportAnswer(
            "thermi-report-20261122-153045.zip", 48_211, ["status.json", "settings.json"], [new ReportGap("snapshot.json", "the sensors' service", "stopped")]);
        yield return ("report", AgentJson.Write(report with { CopyDumps = "Copy-Item" }));
        yield return ("report", AgentJson.Write(report with { NamesKept = true, DumpsHold = "memory", Missing = [] }));

        // The busiest of Windows' recording, as top answers them at the PC and from elsewhere, and an end made and refused.
        var listed = TestFiles.Processes(HostOs.Windows);
        var count = BusyPrograms.Count(listed.Before, listed.After, listed.Between, HostOs.Windows, ProgramSort.Cpu, ProcessAnswers.MaxCount);
        yield return ("top", AgentJson.Write(ProcessAnswers.Top(count, 1, default)));
        yield return ("top", AgentJson.Write(ProcessAnswers.Top(count, 1, new AgentCaller(Remote: true))));
        var first = count.Programs[0];
        yield return ("end", AgentJson.Write(ProcessAnswers.Ended(first, [(first.Processes[0].Id, EndOutcome.Ended), (1, EndOutcome.Replaced)], 1)));
        yield return ("end", AgentJson.Write(ProcessAnswers.Refused(Refusal.ProcessProtected)));

        // The fans as a service answers them while a known fan program runs, a Mac's, and a fans full made and refused.
        CurvePoint[] curve = [new(40, 30), new(80, 100)];
        var held = new FanViewFan("/lpc/nct6798d/0/control/1", "Fan #2")
        {
            Speed = 1220,
            Duty = 55,
            Curve = curve,
            Floor = 35,
            State = FanState.FanProgram,
            Choice = new FanChoice { Mode = FanMode.Curve, Points = curve, Sources = ["/intelcpu/0/temperature/18"] },
        };
        var fans = new FanView(On: true)
        {
            Fans = [held, new FanViewFan("/lpc/nct6798d/0/control/0", "Fan #1") { Refusal = FanRefusal.NotOnAllowList }],
            Program = "FanControl",
            Lost = ["/lpc/nct6798d/0/control/2"],
        };
        yield return ("fans", AgentJson.Write(FansAnswer.Of(fans)));
        yield return ("fans", AgentJson.Write(FansAnswer.Mac(TestRecordings.Series(TestRecordings.MacMini)[0])));
        yield return ("fans-full", AgentJson.Write(FansFullAnswer.Made(fans, FanMessage.DefaultMinutes, DateTimeOffset.UnixEpoch)));
        yield return ("fans-full", AgentJson.Write(FansFullAnswer.Refused(Refusal.FansOff)));

        // A bar's line while the sensors read, and while they are stopped.
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        foreach (var (snapshot, state) in new[] { (TestRecordings.Read(TestRecordings.Admin), ServiceState.Running), (null, ServiceState.Stopped) })
        {
            var input = new TrayInput(snapshot, state, english, Texts.English, false, "") { Os = HostOs.Linux };
            yield return ("bar", BarLine.Of(new ThermiConfig(), 0, input, null).Json());
        }
    }

    /// <summary>The answers the SDK reads, which leaves out <c>report</c>'s: a path for a person to share, not readings.</summary>
    public static IEnumerable<(string Schema, string Json)> Read() => All().Where(answer => answer.Schema is "status" or "read" or "sensors");
}
