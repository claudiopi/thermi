extern alias sensors;

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Updates;
using Thermi.Tests.Shared.Updates;
using AppSwap = sensors::Thermi.Sensors.MacOS.Updates.AppSwap;
using MacUpdateBuild = sensors::Thermi.Sensors.MacOS.Updates.MacUpdateBuild;
using MacUpdater = sensors::Thermi.Sensors.MacOS.Updates.MacUpdater;
using ManifestClient = sensors::Thermi.Sensors.Windows.Updates.ManifestClient;
using UpdateFolder = sensors::Thermi.Sensors.MacOS.Updates.UpdateFolder;
using UpdateStateFile = sensors::Thermi.Sensors.MacOS.Updates.UpdateStateFile;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The updates switch and channel on a Mac (<c>docs/specs/017-updates-switch/spec.md</c>): the service's updater reads the
/// person's choices from its state before each check.
/// </summary>
[Trait("Page", "None")]
public sealed class UpdatesSwitchTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static readonly ReleaseVersion Running = new(1, 0, 1, "beta", 1);

    private static readonly ReleaseVersion OlderStable = new(1, 0, 0);

    private static readonly ReleaseVersion NewerStable = new(1, 1, 0);

    private static readonly ReleaseVersion NewerBeta = new(1, 1, 0, "beta", 1);

    // A6's Mac rows: updates turned off with a check due and a version on offer, the service's check by hand, as About's
    // and --check-updates run it, and its timer's check ask the channel nothing and write no check down, so it stays due,
    // and hold the service for none; turned on again, with no restart, the timer's next minute takes the check. A Mac swaps
    // a version at once, so it never holds one ready to switch to.
    [Fact(Timeout = Bound.Test)]
    public async Task OffUpdatesTakeNoStep()
    {
        var stop = TestContext.Current.CancellationToken;
        await using var mac = new UpdateMac();
        var due = mac.Clock.GetUtcNow() - TimeSpan.FromHours(2);
        mac.Folder.Write(new UpdateState { Installed = Running, LastCheck = due, AutoUpdates = false });
        mac.Publish(Manifest.Stable, NewerStable);
        var updater = mac.Updater();
        using var served = new CancellationTokenSource();

        var running = updater.RunAsync(served.Token, stop);
        var heldAtStart = updater.Holding;
        await updater.CheckAsync(stop);
        await mac.Clock.StepAsync(Minute);
        await mac.Clock.SettledAsync();
        var (askedOff, checkedOff, held) = (mac.Asked, mac.Folder.Read().LastCheck, heldAtStart || updater.Holding);
        mac.Folder.Write(mac.Folder.Read() with { AutoUpdates = true });
        await mac.Clock.StepAsync(Minute);
        await mac.Clock.SettledAsync();
        var onAgain = mac.Asked;
        await served.CancelAsync();

        Assert.False(await running);
        Assert.Equal(("", (DateTimeOffset?)due, false, Manifest.Stable), (askedOff, checkedOff, held, onAgain));
    }

    // The window's switch and channel, written while a check holds the state, as one run by hand or launchd's does: a choice
    // tries again on the clock until the check lets go, then is written; one the check held for a minute writes nothing and
    // fails, for the person to try again.
    [Fact(Timeout = Bound.Test)]
    public async Task TheWindowsChoiceWaitsForTheCheck()
    {
        var stop = TestContext.Current.CancellationToken;
        await using var mac = new UpdateMac();
        mac.Folder.Write(new UpdateState { Installed = Running });
        var window = new UpdateStateFile(mac.Folder.Update);
        bool heldThrough;
        UpdateState afterFailing;
        Task<bool> waiting;
        using (mac.Folder.Hold())
        {
            var failing = window.ChangeAsync(state => state with { AutoUpdates = false }, mac.Clock, stop);
            await mac.Clock.StepAsync(UpdateStateFile.LockWait);
            heldThrough = await failing;
            afterFailing = mac.Folder.Read();

            waiting = window.ChangeAsync(state => state with { Channel = Manifest.Beta }, mac.Clock, stop);
            await mac.Clock.StepAsync(UpdateStateFile.LockWait - TimeSpan.FromSeconds(1));
            await mac.Clock.SettledAsync();
        }

        await mac.Clock.StepAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(
            (false, null, true, (string?)Manifest.Beta, Running),
            (heldThrough, afterFailing.AutoUpdates, await waiting, mac.Folder.Read().Channel, mac.Folder.Read().Installed));
    }

    // A13's Mac rows: thermi running a beta, for a table of the channels the state names, its next check, after one on the
    // other channel and with no restart, reads the chosen channel's manifest, and goes for a newer version, never an older
    // one. This build names no Developer ID team, so it refuses the app it goes for before it downloads it, for good: which
    // app it refused tells which version it took. Which versions a plan takes is Core's UpdatePlan.
    [Theory(Timeout = Bound.Test)]
    [InlineData(Manifest.Beta, "older", "stable beta", Manifest.Beta)]
    [InlineData(Manifest.Stable, "older", "beta stable", null)]
    [InlineData(Manifest.Stable, "newer", "beta stable", Manifest.Stable)]
    public async Task TheChosenChannelIsTheOneChecked(string chosen, string stable, string asked, string? taken)
    {
        var stop = TestContext.Current.CancellationToken;
        await using var mac = new UpdateMac();
        mac.Folder.Write(new UpdateState { Installed = Running, Channel = chosen == Manifest.Beta ? Manifest.Stable : Manifest.Beta });
        var updater = mac.Updater();
        await updater.CheckAsync(stop);

        mac.Folder.Write(mac.Folder.Read() with { Channel = chosen });
        var offered = new Dictionary<string, ReleaseVersion>(StringComparer.Ordinal)
        {
            [Manifest.Stable] = stable == "newer" ? NewerStable : OlderStable,
            [Manifest.Beta] = NewerBeta,
        };
        foreach (var (channel, version) in offered)
        {
            mac.Publish(channel, version);
        }

        await updater.CheckAsync(stop);

        Assert.Equal((asked, taken is null ? null : UpdateMac.Sha(offered[taken])), (mac.Asked, mac.Folder.Read().Refused));
    }

    /// <summary>
    /// A Mac as the service's updater sees it: the person's update folder and <c>thermi.app</c> in a session's home, a
    /// channel on the loopback signed with keys of the test's own, and a clock that says when the updater waits on it.
    /// </summary>
    private sealed class UpdateMac : IAsyncDisposable
    {
        private readonly OwnSession _session = new();
        private readonly ECDsa _release = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly ECDsa _backup = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly List<IDisposable> _owned = [];

        public UpdateMac()
        {
            Folder = new UpdateFolder(Path.Combine(_session.Home, "Library", "Application Support", "thermi"));
        }

        public LocalChannel Channel { get; } = new();

        public WaitingClock Clock { get; } = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

        public UpdateFolder Folder { get; }

        /// <summary>Each manifest the updater asked the channel for, by its channel's name.</summary>
        public string Asked => string.Join(' ', Channel.Paths.Select(path => Path.GetFileNameWithoutExtension(path)));

        /// <summary>
        /// The service's updater, running <see cref="Running"/> from an app the person owns, which answers no version, as
        /// one that cannot tell it was swapped. The download's idle limit is on a clock of its own, never stepped.
        /// </summary>
        public MacUpdater Updater()
        {
            var app = Directory.CreateDirectory(Path.Combine(_session.Home, "Applications", "thermi.app")).FullName;
            var build = new MacUpdateBuild(Channel.Address, _release.ExportSubjectPublicKeyInfo(), _backup.ExportSubjectPublicKeyInfo(), Team: null, Running);
            var client = new ManifestClient(new FakeTimeProvider());
            _owned.Add(client);
            return new MacUpdater(build, Folder, new AppSwap(app, Folder, team: null, TimeProvider.System), client, Clock, _ => { });
        }

        /// <summary>Serves <paramref name="channel"/>'s manifest, offering <paramref name="version"/>'s app, signed with the release key.</summary>
        public void Publish(string channel, ReleaseVersion version)
        {
            var app = new Package(new Uri(Channel.Address, $"zips/{version}/thermi.app.zip"), 1024, Sha(version));
            var manifest = new Manifest { Channel = channel, Sequence = 2, Expires = Clock.GetUtcNow().AddDays(30), Version = version, Mac = app };
            Channel.Serve($"/v1/{channel}.json", ManifestEnvelope.Seal(manifest, _release));
        }

        /// <summary>The SHA-256 a manifest names for <paramref name="version"/>'s app, one of its own.</summary>
        public static string Sha(ReleaseVersion version) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(version.ToString())));

        public async ValueTask DisposeAsync()
        {
            foreach (var owned in _owned)
            {
                owned.Dispose();
            }

            await Channel.DisposeAsync();
            Clock.Dispose();
            _release.Dispose();
            _backup.Dispose();
            await _session.DisposeAsync();
        }
    }
}
