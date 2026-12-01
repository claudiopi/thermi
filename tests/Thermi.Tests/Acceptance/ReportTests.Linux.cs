using System.Text.Json.Nodes;
using Thermi.Cli.Reports;
using Thermi.Core.Bridge;
using Thermi.Core.Settings;

namespace Thermi.Tests.Acceptance;

/// <summary>A report on Linux (R18, R19, R22 and R23): the journal's lines of thermi's, and with <c>--dumps</c> the cores the system keeps.</summary>
public sealed partial class ReportTests
{
    // Rows: each a system of its own, which keeps the cores its way or none, hands them over or fails, and lets this user
    // read its journal or not.
    [Theory]
    [InlineData(true, "listed", false)]
    [InlineData(false, null, true)]
    [InlineData(true, null, false)]
    [InlineData(true, "unsaved", false)]
    [InlineData(true, "failed", false)]
    public async Task TheLinuxReportReadsTheJournalAndItsCores(bool journalRead, string? coredumpctl, bool apport)
    {
        _rig.Os = HostOs.Linux;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));

        // journalctl as this user runs it, the system's lines only where it may read them, the person's own after them.
        var lines = await File.ReadAllLinesAsync(Recording("journal.jsonl"), TestContext.Current.CancellationToken);
        string[] own = [.. lines.Where(line => line.Contains("_SYSTEMD_USER_UNIT", StringComparison.Ordinal))];
        // A system whose tools fail fails to read the person's journal too.
        _rig.Journal = new JournalRead(journalRead ? lines : own, journalRead)
        {
            Unread = coredumpctl == "failed" ? ["journalctl --user ended with 1: Failed to open journal: Permission denied"] : [],
        };
        var listed = coredumpctl is "listed" or "unsaved"
            ? await File.ReadAllTextAsync(Recording("coredumpctl.json"), TestContext.Current.CancellationToken)
            : null;
        // apport's files as find listed them, one gone since.
        string[] crashes = [.. Directory.GetFiles(Recording("apport")), Path.Combine(Recording("apport"), "_usr_lib_thermi_thermi.1003.crash")];
        _rig.Cores = new KeptCores(listed, apport ? crashes : null)
        {
            Unlisted = coredumpctl == "failed" ? "coredumpctl list ended with 1: Failed to acquire bus." : null,
            Elsewhere = apport ? ["/var/crash/_usr_lib_thermi_thermi-sensors.971.crash", "/var/crash/_usr_bin_gnome-shell.120.crash"] : [],
        };

        // coredumpctl lists a core by its compressed size, and hands it over whole: the service's, 300 MB, lists as 50.
        _rig.CoreBytes = pid => pid == 4102 ? 300L * 1024 * 1024 : 12 * 1024 * 1024;
        _rig.CoresRefused = coredumpctl == "unsaved" ? [4101] : [];

        var plain = Checked(await _rig.RunAsync("report", "--out", "plain.zip"));
        var zip = Zip(plain);
        Assert.DoesNotContain(zip.Keys, name => name.StartsWith("dumps/", StringComparison.Ordinal));
        Assert.Empty(_rig.CoresSaved);

        // thermi's lines of the week, in time's order: the service's, systemd's of its unit, one that is no UTF-8,
        // systemd-coredump's of its core, with the stack, one only its process names, and the overlay's; not one cut short
        // or with no time.
        var journal = zip["journal.log"].Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => !line.StartsWith(' ')).ToList();
        Assert.Equal(journalRead ? 6 : 1, journal.Count);
        Assert.Equal(journal.Order(StringComparer.Ordinal), journal);
        var why = plain["missing"]!.AsArray()
            .Where(gap => (string)gap!["part"]! == "journal.log")
            .ToDictionary(gap => (string)gap!["where"]!, gap => (string)gap!["why"]!);
        Assert.Equal(journalRead, !why.ContainsKey("the system's journal"));
        Assert.All(journalRead ? [] : JournalLines.Groups, group => Assert.Contains(group, why["the system's journal"], StringComparison.Ordinal));
        Assert.Equal(coredumpctl == "failed", why.ContainsKey("journalctl"));

        TookTheCores(Checked(await _rig.RunAsync("report", "--out", "dumps.zip", "--dumps")), coredumpctl, apport);
    }

    private static void TookTheCores(JsonObject dumps, string? coredumpctl, bool apport)
    {
        var held = Zip(dumps).Keys.Where(name => name.StartsWith("dumps/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        var gaps = dumps["missing"]!.AsArray().Select(gap => ((string)gap!["part"]!, (string)gap["where"]!)).ToList();
        if (coredumpctl is "listed" or "unsaved")
        {
            // The newest three: taken whole past 20 MB, one over 200 MB only named; one this user may not take, and one
            // coredumpctl would not hand over.
            var taken = coredumpctl == "unsaved" ? [4103L] : new[] { 4101L, 4103L };
            Assert.Equal(taken.Select(pid => $"dumps/core.thermi.{pid}"), held);
            Assert.Equal(taken.Length == 2, (long)dumps["bytes"]! > ReportZip.Budget);
            Assert.Contains(gaps, gap => gap.Item1 == "dumps/core.thermi-sensors.4102");
            Assert.Contains(gaps, gap => gap.Item1 == "dumps/core.thermi-sensors.4106");
            Assert.Equal(taken.Length == 1, gaps.Any(gap => gap.Item1 == "dumps/core.thermi.4101"));
        }
        else
        {
            // Only apport's file of thermi's own executable: not one named for it that another program left, nor one that
            // names none before its core. The service's, which its own user owns, is named, as is one gone since it was listed.
            Assert.Equal(apport ? ["dumps/thermi.1000.crash"] : [], held);
            Assert.Equal(apport, gaps.Any(gap => gap.Item1 == "dumps/thermi.1003.crash"));
            Assert.Equal(apport, gaps.Contains(("dumps/thermi-sensors.971.crash", "/var/crash/_usr_lib_thermi_thermi-sensors.971.crash")));
            Assert.DoesNotContain(gaps, gap => gap.Item2.Contains("gnome-shell", StringComparison.Ordinal));
        }

        Assert.Equal(held.Count > 0, dumps["dumpsHold"] is not null);
        Assert.Equal(coredumpctl == "failed", gaps.Contains(("dumps", "coredumpctl")));
        Assert.Equal(coredumpctl is null && !apport, gaps.Contains(("dumps", "coredumpctl and apport")));
    }
}
