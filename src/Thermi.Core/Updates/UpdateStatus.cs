using Thermi.Core.Translations;

namespace Thermi.Core.Updates;

public enum UpdateLineKind
{
    /// <summary>A build from the repo, which never checks.</summary>
    NotUpdating,

    TurnedOff,

    /// <summary>The person who installed thermi turned checks off, which About may turn back on.</summary>
    OffAtInstall,

    /// <summary>A version waits for a quiet moment.</summary>
    Ready,

    /// <summary>No check has worked for <see cref="UpdateStatus.Stale"/>, since <see cref="UpdateLine.At"/>.</summary>
    Unreached,

    UpToDate,

    /// <summary>Up to date, from a check within <see cref="UpdateSchedule.AskEvery"/>.</summary>
    CheckedNow,

    /// <summary>About asked for a check, which the service has not made yet.</summary>
    Checking,

    NotChecked,

    /// <summary>The system's package manager updates thermi, as on Linux, from thermi's repository or the AUR.</summary>
    FromSystem,

    /// <summary>A build with no channel found a newer release on GitHub, <see cref="UpdateLine.Version"/>, which About links to.</summary>
    Released,

    /// <summary>A Mac's app is in place in <see cref="UpdateLine.Version"/>, which this process restarts into at a quiet moment.</summary>
    InPlace,

    /// <summary>The person may not replace a Mac's app, which the service then never updates.</summary>
    CannotReplace,

    /// <summary>
    /// The service, or on Linux the system's package manager, put <see cref="UpdateLine.Version"/> in place of the version this
    /// process runs, which its overlay hands over to at a quiet moment.
    /// </summary>
    Installed,
}

/// <summary><see cref="Restart"/>: the version ready may switch now, if asked.</summary>
public sealed record UpdateLine(UpdateLineKind Kind, bool Beta, ReleaseVersion? Version = null, DateTimeOffset? At = null, bool Restart = false)
{
    public bool TurnOn => Kind == UpdateLineKind.OffAtInstall;

    /// <summary>
    /// Whether the system's updates come from the repository thermi's package added, which the welcome names and the person
    /// may turn off; an AUR package's come with the system's too, from no repository of thermi's.
    /// </summary>
    public bool Repository { get; init; }
}

/// <summary>
/// The one line About shows on updates; nothing else ever shows one, since an update is meant to go unseen, but the menus'
/// row of a newer release in a build with no channel (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md).
/// </summary>
public static class UpdateStatus
{
    /// <summary>How long checks may fail before About says so: long enough for a trip, short enough to notice a proxy.</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromDays(14);

    /// <summary>How long About says it checks before it says what it knows, as a check that hangs would leave it.</summary>
    public static readonly TimeSpan CheckWait = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The line at <paramref name="now"/>, About having <paramref name="asked"/> for a check then: it checks until the
    /// service has checked since a minute before the ask, which the service would not have done again.
    /// </summary>
    public static UpdateLine Of(UpdatePolicy policy, UpdateState state, DateTimeOffset now, DateTimeOffset? asked = null)
    {
        var beta = policy.Channel == Manifest.Beta;
        if (!policy.Built && !policy.Tells)
        {
            return new UpdateLine(UpdateLineKind.NotUpdating, Beta: false);
        }

        if (policy.TurnedOff)
        {
            return new UpdateLine(UpdateLineKind.TurnedOff, beta);
        }

        if (policy.OffAtInstall)
        {
            return new UpdateLine(UpdateLineKind.OffAtInstall, beta);
        }

        if (!policy.Built)
        {
            return new UpdateLine(UpdateLineKind.NotUpdating, Beta: false);
        }

        // A restart asked while a check runs switches once it ends, so the check takes nothing away from it.
        var restart = state.Ready is not null && SwitchHealth.MaySwitch(state, now);
        if (asked is { } ask && now >= ask && now - ask < CheckWait && (state.LastCheck is not { } check || check < ask - UpdateSchedule.AskEvery))
        {
            return new UpdateLine(UpdateLineKind.Checking, beta, Restart: restart);
        }

        if (state.Ready is { } ready)
        {
            return new UpdateLine(UpdateLineKind.Ready, beta, ready, Restart: restart);
        }

        if ((state.LastSuccess ?? state.FirstCheck) is { } since && now - since >= Stale)
        {
            return new UpdateLine(UpdateLineKind.Unreached, beta, At: since);
        }

        return state.LastSuccess is { } last
            ? new UpdateLine(now - last < UpdateSchedule.AskEvery ? UpdateLineKind.CheckedNow : UpdateLineKind.UpToDate, beta, At: last)
            : new UpdateLine(UpdateLineKind.NotChecked, beta);
    }

    /// <summary>
    /// The line on a Mac, whose service swaps the app in as soon as a version passes (docs/adr/0036-mac-updates-that-go-back.md),
    /// so no version waits: an app the person may not replace never updates, and a process whose app was swapped under it,
    /// for a version the service installed, restarts into it.
    /// </summary>
    public static UpdateLine OnMac(UpdatePolicy policy, UpdateState state, MacApp app, DateTimeOffset now, DateTimeOffset? asked = null)
    {
        if (!policy.Built)
        {
            return Of(policy, state, now, asked);
        }

        if (!app.Replaceable)
        {
            return new UpdateLine(UpdateLineKind.CannotReplace, Beta: false);
        }

        return app.Swapped && state.Installed is { } installed && installed != app.Own
            ? new UpdateLine(UpdateLineKind.InPlace, Beta: false, installed, Restart: true)
            : Of(policy, state with { Ready = null }, now, asked);
    }

    /// <summary>
    /// <paramref name="line"/>, unless another version than <paramref name="own"/>, the one this process runs, was
    /// <paramref name="installed"/> under it: then that one, which a restart hands over to at once, as the process would
    /// otherwise wait for the session's quiet moment and look up to date meanwhile. A build that never updates offers none.
    /// </summary>
    public static UpdateLine Installed(UpdateLine line, ReleaseVersion? own, ReleaseVersion? installed) =>
        line.Kind != UpdateLineKind.NotUpdating && own is not null && installed is { } other && other != own
            ? new UpdateLine(UpdateLineKind.Installed, line.Beta, other, Restart: true)
            : line;

    public static string Say(UpdateLine line, Texts texts, IFormatProvider numbers, TimeZoneInfo zone)
    {
        var date = line.At is { } at ? TimeZoneInfo.ConvertTime(at, zone).ToString("d", numbers) : "";
        var said = line.Kind switch
        {
            UpdateLineKind.NotUpdating => texts.Of(WindowText.UpdatesNotUpdating),
            UpdateLineKind.TurnedOff => texts.Of(WindowText.UpdatesTurnedOff),
            UpdateLineKind.OffAtInstall => texts.Of(WindowText.UpdatesOffAtInstall),
            UpdateLineKind.Ready => texts.Format(numbers, WindowText.UpdatesReady, line.Version),
            UpdateLineKind.Unreached => texts.Format(numbers, WindowText.UpdatesUnreached, date),
            UpdateLineKind.UpToDate => texts.Format(numbers, WindowText.UpdatesUpToDate, date),
            UpdateLineKind.NotChecked => texts.Of(WindowText.UpdatesNotChecked),
            UpdateLineKind.Checking => texts.Of(WindowText.UpdatesChecking),
            UpdateLineKind.CheckedNow => texts.Of(WindowText.UpdatesCheckedNow),
            UpdateLineKind.FromSystem => texts.Of(WindowText.UpdatesFromSystem),
            UpdateLineKind.Released => texts.Format(numbers, WindowText.UpdatesReleased, line.Version),
            UpdateLineKind.InPlace => texts.Format(numbers, WindowText.UpdatesInPlace, line.Version),
            UpdateLineKind.CannotReplace => texts.Of(WindowText.UpdatesCannotReplace),
            UpdateLineKind.Installed => texts.Format(numbers, WindowText.UpdatesInstalled, line.Version),
            _ => throw new ArgumentOutOfRangeException(nameof(line), line.Kind, null),
        };
        return line.Beta ? texts.Format(numbers, WindowText.UpdatesBeta, said) : said;
    }
}

/// <summary>
/// A Mac's app as one of its processes sees it: the version it runs, whether the app in place is no longer the one it
/// started from, and whether the person may replace it.
/// </summary>
public sealed record MacApp(ReleaseVersion Own, bool Swapped, bool Replaceable);
