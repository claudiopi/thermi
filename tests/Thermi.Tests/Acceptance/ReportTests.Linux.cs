using Thermi.Cli.Agents;
using Thermi.Cli.Reports;
using Thermi.Core.Bridge;
using Thermi.Core.Settings;

namespace Thermi.Tests.Acceptance;

/// <summary>A report on Linux (R18, R19, R22 and R23): the journal's lines of thermi's, and with <c>--dumps</c> the cores the system keeps.</summary>
public sealed partial class ReportTests
{
    // Rows: each a system of its own, which keeps the cores its way or none, and lets this user read its journal or not.
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    public async Task TheLinuxReportReadsTheJournalAndItsCores(bool journalRead, bool coredumpctl, bool apport)
    {
        _rig.Os = HostOs.Linux;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        _rig.Journal = new JournalRead(await File.ReadAllLinesAsync(Recording("journal.jsonl"), TestContext.Current.CancellationToken), journalRead);
        _rig.Cores = new KeptCores(
            coredumpctl ? await File.ReadAllTextAsync(Recording("coredumpctl.json"), TestContext.Current.CancellationToken) : null,
            apport ? Recording("apport") : null);
        _rig.CoreBytes = 11 * 1024 * 1024;

        var plain = Checked(await _rig.RunAsync("report", "--out", "plain.zip"));
        var zip = Zip(plain);
        Assert.DoesNotContain(zip.Keys, name => name.StartsWith("dumps/", StringComparison.Ordinal));
        Assert.Empty(_rig.CoresSaved);

        // thermi's lines of the week: the service's, systemd's of its unit, the overlay's, and one that is no UTF-8.
        Assert.Equal(4, zip["journal.log"].Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        var groups = Parts(plain).Contains("journal.log")
            ? plain["missing"]!.AsArray().Single(gap => (string)gap!["part"]! == "journal.log")!["why"]!.ToString()
            : null;
        Assert.Equal(journalRead, groups is null);
        Assert.All(journalRead ? [] : JournalLines.Groups, group => Assert.Contains(group, groups, StringComparison.Ordinal));

        var dumps = Checked(await _rig.RunAsync("report", "--out", "dumps.zip", "--dumps"));
        var held = Zip(dumps).Keys.Where(name => name.StartsWith("dumps/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        var gaps = dumps["missing"]!.AsArray().Select(gap => ((string)gap!["part"]!, (string)gap["why"]!)).ToList();
        if (coredumpctl)
        {
            // The newest three: two taken whole past 20 MB, one over 200 MB only named; and one this user may not take.
            Assert.Equal(["dumps/core.thermi.4101", "dumps/core.thermi.4103"], held);
            Assert.Equal([4101L, 4103L], _rig.CoresSaved);
            Assert.True((long)dumps["bytes"]! > ReportZip.Budget);
            Assert.Contains(gaps, gap => gap.Item1 == "dumps/core.thermi-sensors.4102");
            Assert.Contains(gaps, gap => gap.Item1 == "dumps/core.thermi-sensors.4106");
        }
        else
        {
            Assert.Equal(apport ? ["dumps/_usr_lib_thermi_thermi.1000.crash"] : [], held);
        }

        Assert.Equal(held.Count > 0, dumps["dumpsHold"] is not null);
        Assert.Equal(!coredumpctl && !apport, gaps.Contains(("dumps", AgentCommands.NoCores)));
    }
}
