using Thermi.Core.Bridge;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Tests.Bridge;

/// <summary>What the window says of a CPU read without thermi's driver, on each OS's desktop.</summary>
public sealed class DriverTests
{
    // A CPU read without admin rights reads zeros. On Windows the catalog's rows, the CPU temperature's chart and the fan
    // finder say thermi's driver may be missing; Linux's kernel reads a CPU with no driver of thermi's, so there none says it.
    [Theory] // Rows: each OS.
    [InlineData(HostOs.Windows, true)]
    [InlineData(HostOs.Linux, false)]
    public async Task OnlyADesktopThatOffersTheDriverSaysItMayBeMissing(HostOs os, bool said)
    {
        var (catalog, chart, finder) = await RecordedBridge.AskAsync(
            ThermiConfig.New,
            TestRecordings.Read(TestRecordings.NoAdmin),
            os,
            async bridge => (await bridge.Catalog("", [], all: true), await bridge.Chart(Metrics.CpuTemperature.Id), await bridge.Finder()));

        Assert.Equal(
            (said, said, said),
            (catalog.Groups.Any(group => group.Sensors.Any(row => row.Why == NoValue.DriverMayBeMissing)),
                chart?.Empty == ChartEmpty.Driver,
                finder.Refusal == FanFinderRefusal.DriverMayBeMissing));
    }
}
