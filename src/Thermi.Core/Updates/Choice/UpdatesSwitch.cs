using System.Text.Json.Serialization;

namespace Thermi.Core.Updates.Choice;

/// <summary>Why the switch or the channel cannot change, which the window says as its line.</summary>
public enum UpdatesLock
{
    /// <summary>A build that names neither an update channel nor thermi's releases, as one built from source.</summary>
    NotBuilt,

    /// <summary>An administrator's policy decides, on Windows.</summary>
    Policy,

    /// <summary>A Mac whose <c>thermi.app</c> the person cannot replace: the account that installed it updates it.</summary>
    NotOwner,

    /// <summary>Linux from the AUR, whose helper is its channel.</summary>
    Aur,

    /// <summary>Linux with no repository of thermi's, in a build that names no releases.</summary>
    NoRepository,

    /// <summary>The channel only: it applies once updates are on.</summary>
    SwitchOff,
}

/// <summary>The channel's row: beta or stable, and why it cannot change, null where it can.</summary>
public sealed record UpdatesChannel(bool Beta, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] UpdatesLock? Lock);

/// <summary>
/// What the settings window shows of thermi's updates: the switch, and why it cannot change, null where it can; and the
/// channel's row, null where it is not shown, as where the switch holds only the notice of a new version
/// (<see cref="NoticeOnly"/>) or there is nothing of thermi's to turn.
/// </summary>
public sealed record UpdatesSwitch(bool On, UpdatesLock? Lock, UpdatesChannel? Channel)
{
    /// <summary>Whether the switch turns only the notice of a new version, in a build with no update channel that tells of releases.</summary>
    public bool NoticeOnly { get; init; }

    /// <summary>
    /// Whether the updater follows the beta channel, or else stable, from the policy or the OS's own source, which agents
    /// answer whether or not the window shows the channel's row.
    /// </summary>
    public bool FollowsBeta { get; init; }

    /// <summary>Whether there is anything of thermi's to turn, which agents answer as null where there is not.</summary>
    public bool Turns => Lock is not (UpdatesLock.NotBuilt or UpdatesLock.Aur or UpdatesLock.NoRepository);

    /// <summary>
    /// On Windows, from <paramref name="policy"/>: an administrator's <c>Updates</c> decides over the install's choice, and
    /// its <c>UpdateChannel</c> over the install's channel.
    /// </summary>
    public static UpdatesSwitch OnWindows(UpdatePolicy policy)
    {
        if (!policy.Built && !policy.Tells)
        {
            return Nothing(UpdatesLock.NotBuilt);
        }

        var noticeOnly = !policy.Built;
        var on = !policy.Off;
        var beta = policy.Channel == Manifest.Beta;
        var locked = policy.UpdatesByPolicy ? UpdatesLock.Policy : (UpdatesLock?)null;
        var channel = noticeOnly ? null : new UpdatesChannel(beta, locked ?? (policy.ChannelByPolicy ? UpdatesLock.Policy : OffLock(on)));
        return new(on, locked, channel) { NoticeOnly = noticeOnly, FollowsBeta = beta };
    }

    /// <summary>
    /// On a Mac, from <paramref name="policy"/>, <see cref="UpdatePolicy.OnMac"/>'s of the service's state; an app the person
    /// cannot replace, not <paramref name="replaceable"/>, is updated by the account that installed it.
    /// </summary>
    public static UpdatesSwitch OnMac(UpdatePolicy policy, bool replaceable)
    {
        if (!policy.Built && !policy.Tells)
        {
            return Nothing(UpdatesLock.NotBuilt);
        }

        var beta = policy.Channel == Manifest.Beta;
        if (policy.Built && !replaceable)
        {
            return new(On: false, UpdatesLock.NotOwner, new UpdatesChannel(beta, UpdatesLock.NotOwner)) { FollowsBeta = beta };
        }

        var on = !policy.Off;
        return policy.Built
            ? new(on, Lock: null, new UpdatesChannel(beta, OffLock(on))) { FollowsBeta = beta }
            : new(on, Lock: null, Channel: null) { NoticeOnly = true, FollowsBeta = beta };
    }

    /// <summary>
    /// On Linux, from thermi's repository file, <paramref name="aptSources"/> or <paramref name="dnfRepo"/>, null where
    /// missing; from the AUR, whose helper updates it; or, with no repository in a build that tells of releases, from
    /// <paramref name="noticeChoice"/>, <c>autoUpdates</c> in <c>updates.json</c>, on unless false.
    /// </summary>
    public static UpdatesSwitch OnLinux(string? aptSources, string? dnfRepo, bool aur, bool tells, bool? noticeChoice)
    {
        if (aur)
        {
            return Nothing(UpdatesLock.Aur);
        }

        if (RepositoryFile.Of(aptSources, dnfRepo) is { } repository)
        {
            var (on, beta) = (RepositoryFile.IsOn(repository.Kind, repository.Text), RepositoryFile.Channel(repository.Kind, repository.Text) == Manifest.Beta);
            return new(on, Lock: null, new UpdatesChannel(beta, OffLock(on))) { FollowsBeta = beta };
        }

        return tells
            ? new(noticeChoice != false, Lock: null, Channel: null) { NoticeOnly = true }
            : Nothing(UpdatesLock.NoRepository);
    }

    private static UpdatesSwitch Nothing(UpdatesLock why) => new(On: false, why, Channel: null);

    private static UpdatesLock? OffLock(bool on) => on ? null : UpdatesLock.SwitchOff;
}
