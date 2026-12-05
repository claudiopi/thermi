using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// The history's folder on Windows (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): what a backup or another
/// user of the PC could read of it, the folder and every file thermi writes there, and what a backup that holds a file as
/// the history is cleared keeps of it.
/// </summary>
public sealed class ArchiveWindowsTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 3, 10, 8, 0, 0, TimeSpan.Zero);
    private static readonly Series CpuTemperature = new(Metrics.CpuTemperature.Id, SensorKind.Temperature);

    // The minute whose settings were not read yet, or broken, which keeps nothing.
    private const int Unread = 90;

    private readonly string _local = Path.Combine(AppContext.BaseDirectory, "archives", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _clock = new(Start);

    public void Dispose() => Directory.Delete(_local, recursive: true);

    [Fact]
    public async Task TheWindowsArchiveIsThePersonsAlone()
    {
        // A LOCALAPPDATA every user of the PC may read, as a profile moved by hand or a tool's copy can leave it.
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var open = new DirectorySecurity();
        var inherited = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        open.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.ReadAndExecute, inherited, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(_local).SetAccessControl(open);
        var folder = Path.Combine(_local, "thermi", "history");
        var raised = Path.Combine(_local, "raised");

        // thermi makes the folder as it starts recording as the person, and nothing when it runs raised.
        await RecordAsync(raised, new FakeTimeProvider(Start), raised: true, minutes: 2);
        await RecordAsync(folder, _clock, raised: false, minutes: 125);
        Assert.False(Directory.Exists(raised));

        var rules = new DirectoryInfo(folder).GetAccessControl();
        Assert.True(rules.AreAccessRulesProtected);
        Assert.Equal(Owners(), Granted(rules));

        // Every file thermi writes there, its minutes, the hours rolled up and written anew, the lock and the clear's time,
        // is theirs alone too.
        var store = new ArchiveStore(folder, _clock);
        await KeepAsync(store);
        Assert.All(Directory.GetFiles(folder), file => Assert.Equal(Owners(), Granted(new FileInfo(file).GetAccessControl())));
        await ClearedWhileHeldAsync(store);
        Assert.All(Directory.GetFiles(folder), file => Assert.Equal(Owners(), Granted(new FileInfo(file).GetAccessControl())));
    }

    // The overlay's tick at each minute's start and two readings in it, of the snapshots recorded as administrator in turn,
    // with the history on, but for the minute whose settings were not known.
    private static async Task RecordAsync(string folder, FakeTimeProvider clock, bool raised, int minutes)
    {
        Snapshot[] snapshots = [TestRecordings.Read(TestRecordings.Admin), TestRecordings.Read(TestRecordings.AdminVoltages)];
        var turn = 0;
        await using var recorder = new ArchiveRecorder(new ArchiveStore(folder, clock), clock, NullLogger.Instance, raised);
        for (var minute = 0; minute < minutes; minute++)
        {
            clock.SetUtcNow(Start.AddMinutes(minute));
            recorder.Tick();
            foreach (var second in (int[])[10, 40])
            {
                clock.SetUtcNow(Start.AddMinutes(minute).AddSeconds(second));
                recorder.Record(minute == Unread ? null : new ThermiConfig(), snapshots[turn++ % snapshots.Length]);
            }
        }
    }

    // An hour past the recording, its hours rolled up; then a minute another session wrote late in an hour already rolled up,
    // a write a crash cut short and the minute after it, a file that holds nothing, a day past its week and one past the
    // hours' 400 days, and a file a write cut short left beside. Each of the two upkeeps drops one day of each kind past its
    // days, oldest first.
    private async Task KeepAsync(ArchiveStore store)
    {
        var cancel = TestContext.Current.CancellationToken;
        _clock.SetUtcNow(Start.AddHours(3).AddMinutes(5));
        await UpkeepAsync(store);
        var late = new SessionFile();
        store.AppendMinute(Minute(Start, CpuTemperature), "late", late);
        await File.AppendAllBytesAsync(late.Path!, [40, 0, 0], cancel);
        store.AppendMinute(Minute(Start.AddMinutes(150), CpuTemperature), "late", new SessionFile());
        await File.WriteAllBytesAsync(Path.Combine(store.Folder, ArchiveFiles.MinutesName(Start.AddMinutes(151), "empty")), [0], cancel);
        store.AppendMinute(Minute(Start.AddMinutes(151), CpuTemperature), "empty", new SessionFile());
        store.AppendMinute(Minute(Start.AddDays(-9), CpuTemperature), "old", new SessionFile());
        store.AppendMinute(Minute(Start.AddDays(-500), CpuTemperature), "older", new SessionFile());
        await File.WriteAllBytesAsync(Path.Combine(store.Folder, $"{ArchiveFiles.FreshPrefix}hours-cut.v1"), [1], cancel);
        await UpkeepAsync(store);
        await UpkeepAsync(store);

        var (minutes, hours) = store.Read(Start, Start.AddHours(3), series => series == CpuTemperature);
        Assert.Equal((60 * 2) + 1, hours.Single(hour => hour.Start == Start).Summaries[CpuTemperature].Readings);
        int[] recorded = [.. Enumerable.Range(0, 125).Where(minute => minute != Unread), 150, 151];
        Assert.Equal(recorded, minutes.Select(minute => (int)(minute.Start - Start).TotalMinutes).Distinct().Order());
        var left = Directory.GetFiles(store.Folder).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(left, name => name!.EndsWith("-old.v1", StringComparison.Ordinal) || name.EndsWith("-older.v1", StringComparison.Ordinal)
            || name.StartsWith(ArchiveFiles.FreshPrefix, StringComparison.Ordinal));

        // The hour of the day past its week stays, as the hours are kept 400 days.
        Assert.Equal(Start.AddDays(-9), store.Oldest());
    }

    // A backup holds a session's file of the day as the history is cleared half an hour into its hour, and the session writes
    // on: from the clear nothing before it is read or named, the drop while the file is held leaves it, and once it is let go
    // the drop writes it anew without what came before the clear.
    private async Task ClearedWhileHeldAsync(ArchiveStore store)
    {
        var gone = new Series("before.clear", SensorKind.Load);
        var hour = Start.AddHours(3);
        var cleared = hour.AddMinutes(30);
        _clock.SetUtcNow(cleared);
        var session = new SessionFile();
        store.AppendMinute(Minute(hour, gone), "backed-up", session);
        for (var minute = 1; minute < 30; minute++)
        {
            store.AppendMinute(Minute(hour.AddMinutes(minute), CpuTemperature), "backed-up", session);
        }

        await using (new FileStream(session.Path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.True(await store.UnderLockAsync(store.Clear, TestContext.Current.CancellationToken));
            for (var minute = 30; minute < 35; minute++)
            {
                store.AppendMinute(Minute(hour.AddMinutes(minute), CpuTemperature), "backed-up", session);
            }

            _clock.SetUtcNow(hour.AddMinutes(35));
            Assert.Equal(CpuTemperature, Assert.Single(store.Catalogued()));
            await UpkeepAsync(store);
            Assert.Contains(gone.Id, await File.ReadAllTextAsync(session.Path!, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        await UpkeepAsync(store);
        Assert.Equal(cleared, store.Read(hour, hour.AddHours(1)).Minutes.Min(minute => minute.Start));
        Assert.Equal(hour.AddMinutes(34), store.LastRecorded());
        Assert.DoesNotContain(Directory.GetFiles(store.Folder), name => File.ReadAllText(name).Contains(gone.Id, StringComparison.Ordinal));
    }

    private static async Task UpkeepAsync(ArchiveStore store) =>
        Assert.True(await store.UnderLockAsync(
            () =>
            {
                store.RollUp();
                store.Drop();
            },
            TestContext.Current.CancellationToken));

    // A minute of one reading of the series.
    private static ArchiveRecord Minute(DateTimeOffset start, Series series) => new(start, new Dictionary<Series, Summary> { [series] = Summary.Of(50) });

    private static string[] Owners() =>
    [
        .. new[]
        {
            WindowsIdentity.GetCurrent().User!.Value,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value,
        }.Order(StringComparer.Ordinal),
    ];

    private static string[] Granted(FileSystemSecurity rules) =>
    [
        .. rules.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Where(rule => rule.AccessControlType == AccessControlType.Allow)
            .Select(rule => rule.IdentityReference.Value).Distinct().Order(StringComparer.Ordinal),
    ];
}
