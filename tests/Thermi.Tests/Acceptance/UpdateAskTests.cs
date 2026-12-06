using System.Globalization;
using Thermi.Core.Translations;
using Thermi.Core.Updates;

namespace Thermi.Tests.Acceptance;

/// <summary>Spec 004, R23, R25 and R36: About's line on updates, and the check it asks for as it opens, as Chrome's About page does.</summary>
public sealed class UpdateAskTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    // It says it checks while the service has not checked since, for half a minute at most and never before the ask; a check a minute before the ask
    // answers it at once, and one that just worked says so; a version ready with no switch held offers a restart, while it checks too.
    [Theory] // Rows: each is one operand of the Checking condition at its edge, or of a Ready line's restart
    [InlineData(31, 3600, null, false, UpdateLineKind.UpToDate, false)]
    [InlineData(5, 50, null, false, UpdateLineKind.CheckedNow, false)]
    [InlineData(5, 70, null, false, UpdateLineKind.Checking, false)]
    [InlineData(-10, 3600, null, false, UpdateLineKind.UpToDate, false)]
    [InlineData(5, 2, "1.3.0", false, UpdateLineKind.Ready, true)]
    [InlineData(5, 70, "1.3.0", false, UpdateLineKind.Checking, true)]
    [InlineData(null, 3600, "1.3.0", true, UpdateLineKind.Ready, false)]
    public void AboutAsksForACheck(int? asked, int checkedAgo, string? ready, bool held, UpdateLineKind kind, bool restart)
    {
        var policy = new UpdatePolicy(Built: true, TurnedOff: false, Manifest.Stable);
        var state = new UpdateState
        {
            Ready = ready is null ? null : ReleaseVersion.Parse(ready),
            LastCheck = Now.AddSeconds(-checkedAgo),
            LastSuccess = Now.AddSeconds(-checkedAgo),
            SwitchAfter = held ? Now.AddHours(1) : null,
        };

        var line = UpdateStatus.Of(policy, state, Now, asked is { } ago ? Now.AddSeconds(-ago) : null);

        Assert.Equal((kind, restart), (line.Kind, line.Restart));
        Assert.All(Texts.Languages, language => Assert.NotEmpty(UpdateStatus.Say(line, Texts.Of(language), CultureInfo.InvariantCulture, TimeZoneInfo.Utc)));
    }

    // A build's address and signers (a release one without them never updates), the policy's Updates and the install's, a
    // ready version, the last checks, beta.
    [Theory] // Rows: each is one operand of a build that updates or of who turned updates off, or a line A13 states; 13 and 14 days sit either side of stale
    [InlineData(null, "- -", null, 1, null, false, UpdateLineKind.NotUpdating)]
    [InlineData("https://u/v1/", "- -", null, 1, null, false, UpdateLineKind.NotUpdating)]
    [InlineData("http://127.0.0.1:8765/v1/", "- -", null, 1, null, false, UpdateLineKind.UpToDate)]
    [InlineData("https://u/v1/ AB", "0 -", null, 1, null, false, UpdateLineKind.TurnedOff)]
    [InlineData("https://u/v1/ AB", "- 0", null, 1, null, true, UpdateLineKind.OffAtInstall)]
    [InlineData("https://u/v1/ AB", "1 0", null, 1, null, false, UpdateLineKind.UpToDate)]
    [InlineData("https://u/v1/ AB", "- 1", "1.3.0", 20, null, false, UpdateLineKind.Ready)]
    [InlineData("https://u/v1/ AB", "- -", null, 13, null, true, UpdateLineKind.UpToDate)]
    [InlineData("https://u/v1/ AB", "- -", null, 14, null, false, UpdateLineKind.Unreached)]
    [InlineData("https://u/v1/ AB", "- -", null, null, 15, false, UpdateLineKind.Unreached)]
    [InlineData("https://u/v1/ AB", "- -", null, null, 2, false, UpdateLineKind.NotChecked)]
    public void TheUpdateLineSaysWhatThisPcDoes(string? build, string updates, string? ready, int? success, int? first, bool beta, UpdateLineKind kind)
    {
        var parts = build?.Split(' ');
        var values = updates.Split(' ').Select(value => value == "-" ? null : (object)int.Parse(value, CultureInfo.InvariantCulture)).ToList();
        var policy = UpdatePolicy.Of(UpdatePolicy.Updates(parts?[0], parts?.ElementAtOrDefault(1)), values[0], beta ? " Beta " : "stable", values[1]);
        var state = new UpdateState
        {
            Ready = ready is null ? null : ReleaseVersion.Parse(ready),
            LastSuccess = success is { } days ? Now.AddDays(-days) : null,
            FirstCheck = first is { } since ? Now.AddDays(-since) : null,
        };

        var line = UpdateStatus.Of(policy, state, Now);

        Assert.Equal((kind, kind == UpdateLineKind.OffAtInstall), (line.Kind, line.TurnOn));
        Assert.Equal(policy.Built && kind is not (UpdateLineKind.TurnedOff or UpdateLineKind.OffAtInstall), policy.Checks);
        Assert.Equal(beta, line.Beta);
        Assert.All(Texts.Languages, language =>
        {
            var said = UpdateStatus.Say(line, Texts.Of(language), CultureInfo.GetCultureInfo(language), TimeZoneInfo.Utc);
            Assert.Equal(ready is not null, said.Contains(ready ?? "-", StringComparison.Ordinal));
        });
    }

    // Spec 008's R3: a Mac's service swaps the app in at once, so a process whose app was swapped under it, for the version
    // the service installed, offers to restart into it; an app the person may not replace says why, where a build updates.
    [Theory] // Rows: each is one operand of OnMac's lines
    [InlineData(false, false, "1.3.0", true, UpdateLineKind.NotUpdating)]
    [InlineData(true, false, "1.3.0", true, UpdateLineKind.CannotReplace)]
    [InlineData(true, true, "1.3.0", true, UpdateLineKind.Installed)]
    [InlineData(true, true, "1.3.0", false, UpdateLineKind.CheckedNow)]
    [InlineData(true, true, "1.2.0", true, UpdateLineKind.CheckedNow)]
    public void AboutOnAMacSaysWhatItsAppIs(bool built, bool replaceable, string installed, bool swapped, UpdateLineKind kind)
    {
        var policy = new UpdatePolicy(built, TurnedOff: false, Manifest.Stable);
        var state = new UpdateState { Installed = ReleaseVersion.Parse(installed), Ready = ReleaseVersion.Parse("1.4.0"), LastSuccess = Now.AddSeconds(-5) };
        var app = new MacApp(ReleaseVersion.Parse("1.2.0")!, swapped, replaceable);

        var line = UpdateStatus.OnMac(policy, state, app, Now);

        Assert.Equal((kind, kind == UpdateLineKind.Installed), (line.Kind, line.Restart));
        Assert.All(Texts.Languages, language =>
        {
            var said = UpdateStatus.Say(line, Texts.Of(language), CultureInfo.GetCultureInfo(language), TimeZoneInfo.Utc);
            Assert.Equal(kind == UpdateLineKind.Installed, said.Contains(installed, StringComparison.Ordinal));
        });
    }

    // Spec 004's R42: a process the service or a package left behind on its own version, as an overlay that waits for the
    // person to leave, offers to restart into the one in place, which it would otherwise look up to date beside; a build
    // that never updates offers none.
    [Theory] // Rows: each is one operand of Installed's condition
    [InlineData(UpdateLineKind.UpToDate, "1.2.0", "1.3.0", UpdateLineKind.Installed)]
    [InlineData(UpdateLineKind.UpToDate, "1.3.0", "1.3.0", UpdateLineKind.UpToDate)]
    [InlineData(UpdateLineKind.UpToDate, "1.2.0", null, UpdateLineKind.UpToDate)]
    [InlineData(UpdateLineKind.UpToDate, null, "1.3.0", UpdateLineKind.UpToDate)]
    [InlineData(UpdateLineKind.NotUpdating, "1.2.0", "1.3.0", UpdateLineKind.NotUpdating)]
    public void AProcessLeftBehindOffersTheRestart(UpdateLineKind was, string? own, string? installed, UpdateLineKind kind)
    {
        var line = UpdateStatus.Installed(new UpdateLine(was, Beta: true), ReleaseVersion.Parse(own), ReleaseVersion.Parse(installed));

        Assert.Equal((kind, kind == UpdateLineKind.Installed, true), (line.Kind, line.Restart, line.Beta));
        Assert.All(Texts.Languages, language =>
        {
            var said = UpdateStatus.Say(line, Texts.Of(language), CultureInfo.GetCultureInfo(language), TimeZoneInfo.Utc);
            Assert.Equal(kind == UpdateLineKind.Installed, said.Contains("1.3.0", StringComparison.Ordinal));
        });
    }

    // Once a minute, and at once with the clock set back.
    [Theory] // Rows: each is one operand of MayAsk; 59 and 60 s sit either side of the minute
    [InlineData(null, true)]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(-10, true)]
    public void AboutAsksOnceAMinute(int? last, bool asks)
    {
        Assert.Equal(asks, UpdateSchedule.MayAsk(last is { } ago ? Now.AddSeconds(-ago) : null, Now));
    }

    // About reads the users' copy with the highest number, the service's newest; nothing else in the folder is one.
    [Fact]
    public void AboutReadsTheNewestCopy()
    {
        string[] names = ["status-9.json", "status-10.json", "state.json", "status-x.json", "status-3.txt", "adopt-undo.json"];

        Assert.Equal([9L, 10L, null, null, null, null], names.Select(UpdateState.SharedNumber));
    }
}
