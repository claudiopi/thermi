namespace Thermi.Core.Updates;

/// <summary>
/// Whether the service checks at all, and which channel: only a build with a key checks, and an administrator's policy,
/// under <c>HKLM\SOFTWARE\Policies\thermi</c>, turns checks off or picks the channel. Beneath the policy, the install's own
/// values hold the person's choices, made as they installed thermi or with General's switch: checks turned off,
/// <see cref="OffByChoice"/>, and the channel.
/// </summary>
public sealed record UpdatePolicy(bool Built, bool TurnedOff, string Channel, bool OffByChoice = false)
{
    public const string Key = @"SOFTWARE\Policies\thermi";

    /// <summary>
    /// The installer's own key, under the machine's or, for a per-user install, the user's: what it was told, as this
    /// choice and whether it installed the sensors alone.
    /// </summary>
    public const string InstallKey = @"SOFTWARE\thermi";

    public const string UpdatesValue = "Updates";

    public const string ChannelValue = "UpdateChannel";

    public bool Checks => Built && !Off;

    /// <summary>
    /// Whether updates are off, by the policy or the person's choice beneath it: what General's switch shows, and what turns
    /// the notice of a new version off in a build that only tells of releases.
    /// </summary>
    public bool Off => TurnedOff || OffByChoice;

    /// <summary>
    /// A build with no channel that tells of a newer release (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md),
    /// which the same choices turn off.
    /// </summary>
    public bool Tells { get; init; }

    /// <summary>
    /// Whether a build pointed at <paramref name="from"/>, with the certificates' thumbprints <paramref name="signers"/>
    /// names, updates itself: only a test channel on this PC goes without the catalog, so a release whose signers went
    /// missing never updates rather than take any zip the manifest key alone signed.
    /// </summary>
    public static bool Updates(string? from, string? signers) =>
        Uri.TryCreate(from, UriKind.Absolute, out var address) && (Signers(signers).Length > 0 || address.IsLoopback);

    /// <summary>The thumbprints a build's <c>ThermiUpdatesSigners</c> lists, separated by semicolons.</summary>
    public static string[] Signers(string? signers) =>
        signers?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>Whether an administrator's policy sets <c>Updates</c>, on or off, so the person's switch cannot change it.</summary>
    public bool UpdatesByPolicy { get; init; }

    /// <summary>Whether an administrator's policy names the channel, of any value, so the person's choice cannot change it.</summary>
    public bool ChannelByPolicy { get; init; }

    /// <summary>
    /// The policy from the registry's values as read: <c>Updates</c> = 0 turns checks off, and the install's <c>Updates</c>,
    /// <paramref name="installed"/>, = 0 turns them off only where the policy sets no number, as an administrator's word
    /// outranks the installer's. The policy's <c>UpdateChannel</c>, of any value, picks the channel, beta for beta and stable
    /// for anything else; without it the install's, <paramref name="installedChannel"/>, does, stable where there is none.
    /// </summary>
    public static UpdatePolicy Of(bool built, object? updates, object? channel, object? installed, object? installedChannel) => new(
        built,
        updates is int off && off == 0,
        ChannelOf(channel ?? installedChannel),
        updates is not int && installed is int chosen && chosen == 0)
    {
        UpdatesByPolicy = updates is int,
        ChannelByPolicy = channel is not null,
    };

    /// <summary>
    /// A Mac's, from the service's <c>update/state.json</c>, which the service, the window and the notice all read through
    /// it: no administrator's word, the person's switch on unless <c>autoUpdates</c> is false, and the channel stable unless
    /// it says beta; no state is on and stable.
    /// </summary>
    public static UpdatePolicy OnMac(bool built, UpdateState? state) =>
        new(built, TurnedOff: false, ChannelOf(state?.Channel), OffByChoice: state?.AutoUpdates == false);

    public static string ChannelOf(object? named) =>
        named is string text && string.Equals(text.Trim(), Manifest.Beta, StringComparison.OrdinalIgnoreCase) ? Manifest.Beta : Manifest.Stable;
}

public static class UpdateSchedule
{
    /// <summary>The service's control code an overlay sends when its session is quiet: Windows lets any signed-in user send it.</summary>
    public const int QuietCode = 128;

    /// <summary>The service's control code About sends as it opens, for a check now.</summary>
    public const int CheckCode = 129;

    /// <summary>The code About's restart sends: a switch to the version ready now, as a quiet session's, without its wait.</summary>
    public const int RestartCode = 130;

    /// <summary>How often About asks, and the service heeds it, at most: reopening it never hammers the channel.</summary>
    public static readonly TimeSpan AskEvery = TimeSpan.FromMinutes(1);

    /// <summary>Whether About may ask again, last asking at <paramref name="last"/>: a clock set back asks at once.</summary>
    public static bool MayAsk(DateTimeOffset? last, DateTimeOffset now) => last is not { } asked || now - asked >= AskEvery || now < asked;

    /// <summary>
    /// Whether an overlay tells the service its session is quiet: a version is ready, its switch is not held and the
    /// session lets it switch.
    /// </summary>
    public static bool SaysQuiet(UpdateState state, SessionFacts session, DateTimeOffset now) =>
        state.Ready is not null && SwitchHealth.MaySwitch(state, now) && Quiet(session, state.ReadyUrgent);

    /// <summary>How often an overlay says so, and the service heeds it, at most.</summary>
    public static readonly TimeSpan QuietEvery = TimeSpan.FromMinutes(1);

    /// <summary>After the service starts: long enough to stay out of Windows' own start.</summary>
    public static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    /// <summary>How long a switch that went back without failing waits, so a slow start or a held pipe takes the sensors away seldom.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromHours(4);

    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(3);

    public static bool DueOnResume(DateTimeOffset now, DateTimeOffset? lastCheck) => lastCheck is not { } last || now - last >= Every;

    /// <summary>On a metered network only an urgent version downloads; the check itself is a few hundred bytes.</summary>
    public static bool MayDownload(bool metered, bool urgent) => !metered || urgent;

    /// <summary>
    /// Whether a session lets a ready version switch now: never with the settings window open or a drag under way; then
    /// at once for an urgent version or once the window asked for the restart, else after <see cref="Idle"/> without input,
    /// with the session locked, or with every overlay hidden, when nobody sees the overlays change.
    /// </summary>
    public static bool Quiet(SessionFacts session, bool urgent) =>
        !session.WindowOpen && !session.Dragging
        && (urgent || session.RestartAsked || session.SinceInput >= Idle || session.Locked || session.AllHidden);

    /// <summary>
    /// How long the program's files must have stayed as they are before a process starts them: a package manager replaces
    /// them one by one, and a start in between would load two versions at once.
    /// </summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Whether a process whose program's files a package changed, <paramref name="sinceChange"/> ago, hands over to them
    /// now, on Linux, where the system's updater changes them (docs/adr/0019-linux.md): once they settled, at the session's
    /// quiet moment, as a version ready switches on Windows. None changed, none hands over.
    /// </summary>
    public static bool HandsOver(TimeSpan? sinceChange, SessionFacts session) => sinceChange >= Settle && Quiet(session, urgent: false);

    /// <summary>The version Restart to update asks an overlay of <paramref name="own"/> to hand over to: the one in place, or else the one ready.</summary>
    public static ReleaseVersion? RestartTo(UpdateState state, ReleaseVersion own) => state.Installed != own ? state.Installed : state.Ready;

    /// <summary>
    /// The version in place an overlay of <paramref name="own"/> hands over to, at a quiet moment or at once when the restart
    /// <paramref name="asked"/> for it: none once its hand-over <paramref name="failed"/>, until a restart asks for it again.
    /// </summary>
    public static ReleaseVersion? HandOverTo(UpdateState state, ReleaseVersion own, IReadOnlySet<ReleaseVersion> failed, ReleaseVersion? asked) =>
        state.Installed is { } installed && installed != own && (installed == asked || !failed.Contains(installed)) ? installed : null;
}

public sealed record SessionFacts(bool WindowOpen, bool Dragging, TimeSpan SinceInput, bool Locked, bool AllHidden)
{
    /// <summary>Whether the settings window's Restart to update asked the overlay to hand over without waiting for the person to leave.</summary>
    public bool RestartAsked { get; init; }
}
