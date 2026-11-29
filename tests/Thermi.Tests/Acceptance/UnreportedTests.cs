using System.Globalization;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Bridge;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// What this PC does not report on the first run (<c>docs/specs/009-first-run/spec.md</c>, R4): the items picked by a
/// metric no sensor is for take no room, and the window's list and thermi-cli say so, while the driver is not missing.
/// </summary>
public sealed class UnreportedTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private static readonly SystemFacts Facts = new(TimeSpan.Zero, null, DateTimeOffset.UnixEpoch);

    // The first overlay, with the CPU fan in a pill of its own, a CPU load picked by hand that is gone, the board's CPU
    // temperature picked by hand, and an item of a metric from a newer thermi's.
    private static readonly ThermiConfig Picked = new()
    {
        Overlays =
        [
            OverlayConfig.First with
            {
                Items =
                [
                    .. OverlayConfig.First.Items.Select(item => item with { Own = item.Id == Metrics.CpuFan.Id }),
                    new() { Id = "gone-load", Sensor = "/intelcpu/0/load/99", Auto = Metrics.CpuLoad.Id },
                    new() { Id = "board-cpu", Sensor = "/lpc/nct6798d/0/temperature/0", Auto = Metrics.CpuTemperature.Id },
                    new() { Id = "newer", Metric = "cpu.newer" },
                ],
            },
        ],
    };

    // A3: the Intel with the driver as a laptop's, derived from the desktop's recording without its board's chip: its fan
    // alone takes no room, frames aside, which have their own rule, and the window's list and thermi-cli say so of exactly
    // it, the list naming the fans, thermi-cli with nothing shown; a metric this version does not know is none of them.
    // Where the CPU reports no temperature, the board's picked by hand stands in for it. Without the driver, and on Linux
    // without the CPU's module, as the Linux desktop's tree derived with its CPU's temperatures taken out, the fan and
    // every value it reads stay. The fan's pill stays its own, and the load picked by hand that is gone shows as missing,
    // as does the load it stands in for.
    [Theory] // Rows: each reader's case, whose rule is its own
    [InlineData("intel-laptop", false, "fan.cpu")]
    [InlineData("intel-no-cpu-temperature", false, "")]
    [InlineData("intel-no-driver", false, "")]
    [InlineData("linux-no-module", true, "")]
    public async Task WhatThisPcDoesNotReportTakesNoRoom(string recorded, bool linux, string leftOut)
    {
        var os = linux ? HostOs.Linux : HostOs.Windows;
        var snapshot = Recorded(recorded);
        var input = new TrayInput(snapshot, ServiceState.Running, English, Texts.English, LightTaskbar: false, "")
        {
            Driver = linux ? null : DriverOffer.Driver,
            Os = os,
        };
        var scene = ThermiMark.Overlay(Picked, 0, input);
        var view = await RecordedBridge.AskAsync(Picked, snapshot, os, bridge => bridge.View());
        var agents = AgentReads.Read([snapshot], Picked, [], os).Values.Where(value => value.Source == ValueSource.Item).ToList();
        var items = Picked.Overlays[0].Items.Select(item => item.Id).ToList();
        // The newer metric's item is one the overlay never draws, whatever this PC reports.
        var left = items.Where(id => id != "newer" && !OverlayLayout.ReadsFrames(Picked.Overlays[0].Items.First(item => item.Id == id)))
            .Except(scene.Items.Select(item => item.Id)).ToList();

        Assert.Equal(
            (leftOut, leftOut, leftOut),
            (string.Join(' ', left), string.Join(' ', items.Where(id => view.Items[id].Unreported is not null)),
                string.Join(' ', agents.Where(value => value.Why == NoValue.Unreported).Select(value => value.Id))));
        Assert.All(left, id => Assert.Equal(
            Texts.English.Of(id == Metrics.CpuFan.Id ? UiText.UnreportedFans : UiText.Unreported), view.Items[id].Unreported));
        Assert.All(agents.Where(value => left.Contains(value.Id)), value => Assert.Null(value.Shown));
        Assert.DoesNotContain(OverlayLayout.Groups(scene.Items), pill => pill.Any(item => item.Id == Metrics.CpuTemperature.Id)
            && pill.Any(item => item.Id == Metrics.CpuLoad.Id));
        var picked = scene.Items.Where(item => item.Id is "cpu.load" or "gone-load").Select(item => item.Value);
        Assert.Equal([ReadingFormatter.Missing, ReadingFormatter.Missing], picked);
    }

    // The laptop keeps the desktop's card as its GPU, as every laptop has one, and the Linux desktop is its tree's last second.
    private static Snapshot Recorded(string recorded)
    {
        var intel = TestRecordings.Read(TestRecordings.IntelAdmin);
        var tree = TestRecordings.Series(TestRecordings.Linux)[^1];
        return recorded switch
        {
            "intel-laptop" => SystemSensors.With(intel with { Sensors = [.. intel.Sensors.Where(sensor => sensor.HardwareType != "SuperIO")] }, Facts),
            "linux-no-module" => SystemSensors.With(
                tree with { Sensors = [.. tree.Sensors.Where(sensor => sensor is not { HardwareType: "Cpu", Type: nameof(SensorKind.Temperature) })] }, Facts),
            _ => DriverLockTests.Recorded(recorded),
        };
    }
}
