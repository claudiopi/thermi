using System.Globalization;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using static Thermi.Tests.Acceptance.Edited;

namespace Thermi.Tests.Acceptance;

/// <summary>What an agent reads is what the overlay shows, from the same snapshots and settings, never a value it made up.</summary>
public sealed class AgentReadTests
{
    [Theory] // Rows: each a recording, as A5 asks of every one.
    [InlineData(TestRecordings.Admin)]
    [InlineData(TestRecordings.NoAdmin)]
    [InlineData(TestRecordings.IntelAdmin)]
    [InlineData(TestRecordings.NetDisk)]
    public void ReadGivesWhatTheOverlayShows(string recording)
    {
        var snapshot = TestRecordings.Read(recording);
        // The last fan the service reads, which the automatic choice never takes first, as the CPU's.
        var fan = snapshot.Sensors.Last(sensor => sensor.Type == "Fan").Id;
        var config = Done(ItemEdits.UseCpuFan(new ThermiConfig(), 0, snapshot, fan));

        var all = AgentReads.Read([snapshot], config, [], HostOs.Windows);

        Assert.Empty(all.Unknown);
        Assert.Equal(
            [
                .. Metrics.All.Where(metric => metric.Kind != SensorKind.Address).Select(metric => metric.Id),
                .. config.Overlays.SelectMany(overlay => overlay.Items).Select(item => item.Id),
            ],
            all.Values.Select(value => value.Id));
        Assert.All(Enum.GetValues<SensorKind>(), kind => Assert.False(string.IsNullOrEmpty(AgentReads.UnitOf(kind)), $"{kind} has no unit."));
        Assert.All(all.Values, value => Assert.True(value.Value is not null || value.Why is not null, $"{value.Id} has no value and no why."));
        Assert.Equal(fan, Assert.Single(all.Values, value => value is { Id: "fan.cpu", Source: ValueSource.Metric }).Sensor);
        if (SensorMap.DriverMayBeMissing(snapshot))
        {
            var temperature = Assert.Single(all.Values, value => value is { Id: "cpu.temperature", Source: ValueSource.Metric });
            Assert.Null(temperature.Value);
            Assert.Equal(NoValue.DriverMayBeMissing, temperature.Why);
            var item = Assert.Single(all.Values, value => value is { Id: "cpu.temperature", Source: ValueSource.Item });
            Assert.Equal((temperature.Sensor, NoValue.DriverMayBeMissing), (item.Sensor, item.Why));
        }

        var shown = OverlayLayout.Build(
            config.Overlays[0], SensorMap.Read(snapshot, config.Overlays[0]), CultureInfo.InvariantCulture, window: WindowSight.Edits);
        Assert.All(shown, item =>
        {
            var read = Assert.Single(all.Values, value => value.Id == item.Id && value.Source == ValueSource.Item);
            Assert.Equal((item.Value, item.Level), (read.Shown, read.Level));
        });

        // An item's id may be a metric's, as the default items' are, so an item is asked for by "item:" and its id.
        var some = AgentReads.Read(
            [snapshot], config, [Metrics.GpuLoad.Id, snapshot.Sensors[0].Id, AgentReads.ItemPrefix + shown[0].Id, "no.such"], HostOs.Windows);

        Assert.Equal(
            [(Metrics.GpuLoad.Id, ValueSource.Metric), (snapshot.Sensors[0].Id, ValueSource.Sensor), (shown[0].Id, ValueSource.Item)],
            some.Values.Select(value => (value.Id, value.Source)));
        Assert.Equal(["no.such"], some.Unknown);

        // Over a series an address keeps no minimum or average; a sensor an earlier sample had and these lack reads as missing.
        var facts = new SystemFacts(TimeSpan.FromHours(1), SystemSensors.AddressOf([192, 168, 1, 2]), DateTimeOffset.UnixEpoch);
        var networked = SystemSensors.With(snapshot, facts);
        var dropped = snapshot.Sensors[0].Id;
        var later = networked with { Sensors = [.. networked.Sensors.Where(sensor => sensor.Id != dropped)] };
        // The address says where the PC is: sensors lists it, its text only when its type is asked for.
        var listed = AgentViews.Sensors(networked, config, null, []).Devices.SelectMany(device => device.Sensors);
        var asked = AgentViews.Sensors(networked, config, null, [SensorKind.Address]).Devices.SelectMany(device => device.Sensors);
        Assert.Equal(
            (true, "192.168.1.2"),
            (listed.Any(sensor => sensor is { Type: SensorKind.Address, Text: null }), asked.Single(sensor => sensor.Type == SensorKind.Address).Text));
        var address = Assert.Single(AgentReads.Read([networked, later], config, [Metrics.LocalIp.Id], HostOs.Windows).Values);
        Assert.Equal(("192.168.1.2", null, null), (address.Text, address.Min, address.Average));
        var missing = Assert.Single(AgentReads.Read([later], config, [dropped], HostOs.Windows, snapshot).Values);
        Assert.Equal((null, NoValue.ReadsNothing), (missing.Value, missing.Why));
        // An item that combines sensors names none of them, nor its metric's.
        var temperatures = snapshot.Sensors.Where(sensor => sensor.Type == "Temperature").Take(2).Select(sensor => sensor.Id).ToList();
        var combined = PowerEdits.SetSensors(config, "cpu.temperature", snapshot, temperatures).Config;
        Assert.Null(Assert.Single(AgentReads.Read([snapshot], combined, [AgentReads.ItemPrefix + "cpu.temperature"], HostOs.Windows).Values).Sensor);
        var gone = Assert.Single(AgentReads.Read([networked, later], config, [dropped], HostOs.Windows).Values);
        Assert.Equal((null, 1), (gone.Value, gone.Samples));
        Assert.Equal([dropped], AgentReads.Read([later], config, [dropped], HostOs.Windows).Unknown);
    }
}
